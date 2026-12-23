package main

import (
	"crypto/sha1"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"hash"
	"io"
	"io/fs"
	"os"
	"os/exec"
	"path/filepath"
	"sort"
	"strings"
	"syscall"
	"time"
)

// A fact is what is true of one path. Two runs that see the same facts see the same input.
//
//	<mode> blob <id>          a file; the id is git's own content id, the mode says executable or not
//	folder                    a folder that was only passed through or looked at
//	folder <sha256>           a folder whose entries were read: names and kinds
//	absent                    asked for, not there
//	<mode> blob <id> -> ...   a link: its text, then the fact of what it leads to
//	index <sha256>            git's index: what is tracked, not the file dates kept in it
//	fixed                     content that its own name fixes: /nix/store
//
// Everything else (a device, an unreadable file) has no fact, and the run is not remembered.
const (
	absent = "absent"
	fixed  = "fixed"
)

type place struct {
	root   string // the worktree
	gitDir string // its git directory
	common string // the git directory all worktrees share
	index  string // the index file in use; git commit may use one of its own
	idLen  int
}

func findPlace() (*place, error) {
	out, err := git(".", "rev-parse", "--path-format=absolute", "--show-toplevel", "--absolute-git-dir", "--git-common-dir", "--show-object-format")
	if err != nil {
		return nil, err
	}
	lines := strings.Split(strings.TrimSpace(string(out)), "\n")
	if len(lines) != 4 {
		return nil, errors.New("not inside a git worktree")
	}
	p := &place{root: lines[0], gitDir: lines[1], common: lines[2], idLen: 40}
	p.index = filepath.Join(p.gitDir, "index")
	if other := os.Getenv("GIT_INDEX_FILE"); other != "" {
		if p.index, err = filepath.Abs(other); err != nil {
			return nil, err
		}
	}
	if lines[3] == "sha256" {
		p.idLen = 64
	}
	return p, nil
}

func git(dir string, args ...string) ([]byte, error) {
	cmd := exec.Command("git", args...)
	cmd.Dir = dir
	var stderr strings.Builder
	cmd.Stderr = &stderr
	out, err := cmd.Output()
	if err != nil {
		return nil, fmt.Errorf("git %s: %v: %s", args[0], err, strings.TrimSpace(stderr.String()))
	}
	return out, nil
}

func under(path, root string) bool {
	return path == root || strings.HasPrefix(path, root) && path[len(root)] == '/' || root == "/"
}

// stamp is what the file system says about a path. It only saves reading a file again, as git's
// index does: ctime cannot be set by hand, and a stamp younger than settle is never trusted.
type stamp struct {
	Size  int64  `json:"s"`
	Mtime int64  `json:"m"`
	Ctime int64  `json:"c"`
	Inode uint64 `json:"i"`
	Dev   uint64 `json:"d"`
	Mode  uint32 `json:"p"`
	Fact  string `json:"f"`
}

const settle = 2 * time.Second

func stampOf(info fs.FileInfo) (stamp, bool) {
	st, ok := info.Sys().(*syscall.Stat_t)
	if !ok {
		return stamp{}, false
	}
	return stamp{Size: st.Size, Mtime: info.ModTime().UnixNano(), Ctime: changeTime(st), Inode: st.Ino, Dev: uint64(st.Dev), Mode: uint32(st.Mode)}, true
}

// surveyor finds facts, each path once, and notes the change time of everything it stands on.
type surveyor struct {
	place  *place
	known  map[string]stamp // from an earlier run
	fresh  map[string]stamp
	facts  map[string]string
	infos  map[string]fs.FileInfo
	latest map[string]bool // paths whose own change time matters
}

func newSurveyor(p *place, known map[string]stamp) *surveyor {
	return &surveyor{place: p, known: known, fresh: map[string]stamp{}, facts: map[string]string{}, infos: map[string]fs.FileInfo{}, latest: map[string]bool{}}
}

var errNoFact = errors.New("it is not a file, a folder or a link")

func (s *surveyor) lstat(path string) (fs.FileInfo, error) {
	if info, ok := s.infos[path]; ok {
		if info == nil {
			return nil, fs.ErrNotExist
		}
		return info, nil
	}
	info, err := os.Lstat(path)
	if errors.Is(err, fs.ErrNotExist) || errors.Is(err, syscall.ENOTDIR) {
		s.infos[path] = nil
		return nil, fs.ErrNotExist
	}
	if err != nil {
		return nil, err
	}
	s.infos[path] = info
	return info, nil
}

func (s *surveyor) fact(path string, listed bool) (string, error) {
	key := path
	if listed {
		key += "/"
	}
	if f, ok := s.facts[key]; ok {
		return f, nil
	}
	f, err := s.find(path, listed, 0)
	if err != nil {
		return "", fmt.Errorf("%s: %w", path, err)
	}
	s.facts[key] = f
	return f, nil
}

func (s *surveyor) find(path string, listed bool, depth int) (string, error) {
	if depth > 40 {
		return "", errors.New("too many links")
	}
	if under(path, "/nix/store") && path != "/nix/store" {
		if _, err := os.Stat(path); err != nil {
			return absent, nil
		}
		return fixed, nil
	}
	// The paths inside it differ per worktree and only say where the git directory is.
	if path == filepath.Join(s.place.root, ".git") || path == filepath.Join(s.place.gitDir, "gitdir") || path == filepath.Join(s.place.gitDir, "commondir") {
		if _, err := s.lstat(path); err != nil {
			return absent, nil
		}
		return "git", nil
	}
	// Walk down: a link among the parents means the real file is somewhere else.
	at := "/"
	parts := strings.Split(strings.Trim(path, "/"), "/")
	for i, part := range parts {
		if part == "" {
			break
		}
		at = filepath.Join(at, part)
		info, err := s.lstat(at)
		if errors.Is(err, fs.ErrNotExist) {
			return absent, nil
		}
		if err != nil {
			return "", err
		}
		if info.Mode()&fs.ModeSymlink == 0 {
			continue
		}
		s.latest[at] = true
		target, err := os.Readlink(at)
		if err != nil {
			return "", err
		}
		to := target
		if !filepath.IsAbs(to) {
			to = filepath.Dir(at) + "/" + to
		}
		to, err = s.settle(to + "/" + strings.Join(parts[i+1:], "/"))
		if err != nil {
			return "", err
		}
		next, err := s.find(to, listed, depth+1)
		if err != nil {
			return "", err
		}
		return "120000 blob " + blobID([]byte(target), s.place.idLen) + " -> " + next, nil
	}
	info, err := s.lstat(at)
	if err != nil {
		return "", err
	}
	if info.IsDir() {
		if !listed {
			return "folder", nil
		}
		s.latest[at] = true
		return s.remembered(at+"/", info, func() (string, error) { return listing(at) })
	}
	if !info.Mode().IsRegular() {
		return "", errNoFact
	}
	s.latest[at] = true
	return s.remembered(at, info, func() (string, error) {
		body, err := os.ReadFile(at)
		if err != nil {
			return "", err
		}
		mode := "100644"
		if info.Mode()&0o111 != 0 {
			mode = "100755"
		}
		return mode + " blob " + blobID(body, s.place.idLen), nil
	})
}

// settle takes ".." out of a path the way the kernel does: after a link, ".." is the parent of
// where the link leads.
func (s *surveyor) settle(path string) (string, error) {
	if !strings.Contains(path, "..") {
		return filepath.Clean(path), nil
	}
	at := "/"
	for _, part := range strings.Split(path, "/") {
		switch part {
		case "", ".":
		case "..":
			if real, err := filepath.EvalSymlinks(at); err == nil {
				at = real
			}
			at = filepath.Dir(at)
		default:
			at = filepath.Join(at, part)
		}
	}
	return at, nil
}

func (s *surveyor) remembered(key string, info fs.FileInfo, find func() (string, error)) (string, error) {
	now, ok := stampOf(info)
	if was, had := s.known[key]; ok && had {
		now.Fact = was.Fact
		if now == was {
			s.fresh[key] = was
			return was.Fact, nil
		}
	}
	began := time.Now()
	fact, err := find()
	if err != nil {
		return "", err
	}
	if ok && now.Ctime < began.Add(-settle).UnixNano() {
		now.Fact = fact
		s.fresh[key] = now
	}
	return fact, nil
}

func listing(dir string) (string, error) {
	entries, err := os.ReadDir(dir)
	if err != nil {
		return "", err
	}
	h := sha256.New()
	for _, e := range entries { // sorted by name
		fmt.Fprintf(h, "%s\x00%s\n", e.Name(), e.Type())
	}
	return "folder " + hex.EncodeToString(h.Sum(nil)), nil
}

// blobID is git's own id of the content, so a file that is changed back has its old id.
func blobID(body []byte, length int) string {
	var h hash.Hash = sha1.New()
	if length == 64 {
		h = sha256.New()
	}
	fmt.Fprintf(h, "blob %d\x00", len(body))
	h.Write(body)
	return hex.EncodeToString(h.Sum(nil))
}

// tracked: git rewrites the index just to refresh file dates, so its fact is what it says is tracked.
// -v shows the flags that hide edits.
func (p *place) tracked() (string, error) {
	cmd := exec.Command("git", "ls-files", "-s", "-v", "-z")
	cmd.Dir = p.root
	// Without this git may write the index back.
	cmd.Env = append(os.Environ(), "GIT_OPTIONAL_LOCKS=0")
	h := sha256.New()
	cmd.Stdout = h
	if err := cmd.Run(); err != nil {
		return "", fmt.Errorf("git ls-files: %w", err)
	}
	return "index " + hex.EncodeToString(h.Sum(nil)), nil
}

func contentSum(path string) (string, error) {
	f, err := os.Open(path)
	if err != nil {
		return "", err
	}
	defer f.Close()
	h := sha256.New()
	if _, err := io.Copy(h, f); err != nil {
		return "", err
	}
	return hex.EncodeToString(h.Sum(nil)), nil
}

// canonical is JSON of arrays and strings only, without spaces or HTML escapes: the same facts give
// the same bytes in every language.
func canonical(value any) ([]byte, error) {
	var b strings.Builder
	e := json.NewEncoder(&b)
	e.SetEscapeHTML(false)
	if err := e.Encode(value); err != nil {
		return nil, err
	}
	return []byte(strings.TrimSuffix(b.String(), "\n")), nil
}

func sumOf(value any) (string, error) {
	body, err := canonical(value)
	if err != nil {
		return "", err
	}
	sum := sha256.Sum256(body)
	return hex.EncodeToString(sum[:]), nil
}

func sorted[V any](set map[string]V) []string {
	out := make([]string, 0, len(set))
	for id := range set {
		out = append(out, id)
	}
	sort.Strings(out)
	return out
}
