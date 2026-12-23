package main

import (
	"bytes"
	"crypto/sha1"
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"fmt"
	"hash"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"sort"
	"strings"
	"syscall"
)

// keyVersion changes whenever the meaning of a key changes, so old passes are never trusted.
const keyVersion = "once/v1"

func git(dir string, args ...string) ([]byte, error) {
	cmd := exec.Command("git", args...)
	cmd.Dir = dir
	var stderr bytes.Buffer
	cmd.Stderr = &stderr
	out, err := cmd.Output()
	if err != nil {
		return nil, fmt.Errorf("git %s: %v: %s", args[0], err, strings.TrimSpace(stderr.String()))
	}
	return out, nil
}

// field writes one length-prefixed value, so no two different inputs can produce the same stream.
func field(h hash.Hash, parts ...string) {
	for _, p := range parts {
		fmt.Fprintf(h, "%d:%s", len(p), p)
	}
	h.Write([]byte{'\n'})
}

// commandKey covers what is run: the exact arguments, the program behind argv[0], the chosen
// environment, extra files and extra path identities.
func commandKey(h hash.Hash, root string, o options) error {
	field(h, keyVersion, version, o.mode)
	field(h, o.argv...)
	cwd, err := os.Getwd()
	if err != nil {
		return err
	}
	rel, err := filepath.Rel(root, cwd)
	if err != nil {
		return err
	}
	field(h, "cwd", rel)
	program, err := exec.LookPath(o.argv[0])
	if err != nil {
		return err
	}
	if program, err = filepath.EvalSymlinks(program); err != nil {
		return err
	}
	field(h, "program", program)
	// A Nix store path names its content. Anything else is keyed by content.
	if !strings.HasPrefix(program, "/nix/store/") {
		sum, err := contentSum(program)
		if err != nil {
			return err
		}
		field(h, "content", sum)
	}
	for _, name := range o.envs {
		value, set := os.LookupEnv(name)
		field(h, "env", name, fmt.Sprint(set), value)
	}
	for _, path := range o.reads {
		sum, err := contentSum(path)
		if errors.Is(err, os.ErrNotExist) {
			sum = "absent"
		} else if err != nil {
			return err
		}
		field(h, "read", path, sum)
	}
	for _, path := range o.stats {
		info, err := os.Stat(path)
		if errors.Is(err, os.ErrNotExist) {
			field(h, "stat", path, "absent")
			continue
		}
		if err != nil {
			return err
		}
		inode := uint64(0)
		if st, ok := info.Sys().(*syscall.Stat_t); ok {
			inode = uint64(st.Ino)
		}
		field(h, "stat", path, info.Mode().String(), fmt.Sprint(info.Size(), info.ModTime().UnixNano(), inode))
	}
	return nil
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

// blobID is git's own id of the working-tree content, so a dirty file that is changed back, or
// committed as it stands, has the key of the committed file.
func blobID(path string, idLength int) (mode, id string, err error) {
	info, err := os.Lstat(path)
	if errors.Is(err, os.ErrNotExist) || errors.Is(err, syscall.ENOTDIR) {
		return "deleted", "", nil
	}
	if err != nil {
		return "", "", err
	}
	var body []byte
	switch {
	case info.Mode()&os.ModeSymlink != 0:
		mode = "120000"
		target, err := os.Readlink(path)
		if err != nil {
			return "", "", err
		}
		body = []byte(target)
	case info.Mode().IsRegular():
		mode = "100644"
		if info.Mode()&0o111 != 0 {
			mode = "100755"
		}
		if body, err = os.ReadFile(path); err != nil {
			return "", "", err
		}
	default:
		return "", "", fmt.Errorf("%s is not a file or a symlink", path)
	}
	h := sha1.New()
	if idLength == 64 {
		h = sha256.New()
	}
	fmt.Fprintf(h, "blob %d\x00", len(body))
	h.Write(body)
	return mode, hex.EncodeToString(h.Sum(nil)), nil
}

// filesKey hashes the command and every file it reads. Clean files cost nothing: git already knows
// their content id. Only changed and untracked files are read.
func filesKey(root string, o options) (string, error) { return hashFiles(root, o, false) }

func hashFiles(root string, o options, mayBeEmpty bool) (string, error) {
	h := sha256.New()
	if err := commandKey(h, root, o); err != nil {
		return "", err
	}
	field(h, append([]string{"paths"}, o.paths...)...)

	specs := append([]string{"--"}, o.paths...)
	type result struct {
		out []byte
		err error
	}
	list := func(args ...string) chan result {
		c := make(chan result, 1)
		go func() {
			out, err := git(root, append(args, specs...)...)
			c <- result{out, err}
		}()
		return c
	}
	tracked := list("ls-files", "-s", "-v", "-z")
	changed := list("diff-files", "--name-only", "-z")
	untracked := list("ls-files", "-o", "--exclude-standard", "-z")
	t, c, u := <-tracked, <-changed, <-untracked
	if err := errors.Join(t.err, c.err, u.err); err != nil {
		return "", err
	}

	entries := map[string]string{}
	dirty := map[string]bool{}
	idLength := 40
	for _, line := range split(t.out) {
		// "<tag> <mode> <id> <stage>\t<path>"
		meta, path, ok := strings.Cut(line, "\t")
		parts := strings.Fields(meta)
		if !ok || len(parts) != 4 {
			return "", fmt.Errorf("unexpected git ls-files line %q", line)
		}
		tag, mode, id, stage := parts[0], parts[1], parts[2], parts[3]
		idLength = len(id)
		entries[path] += mode + " " + id + " " + stage + ";"
		// assume-unchanged (lower case) and skip-worktree (S) hide edits from diff-files.
		if tag != "H" && tag != "M" {
			dirty[path] = true
		}
	}
	for _, path := range split(c.out) {
		dirty[path] = true
	}
	for _, path := range split(u.out) {
		if strings.HasSuffix(path, "/") {
			return "", fmt.Errorf("%s is another git repository", path)
		}
		dirty[path] = true
	}
	for path := range dirty {
		mode, id, err := blobID(filepath.Join(root, path), idLength)
		if err != nil {
			return "", err
		}
		if mode == "deleted" {
			delete(entries, path)
			continue
		}
		entries[path] = mode + " " + id + " 0;"
	}
	if len(entries) == 0 && !mayBeEmpty {
		return "", errors.New("no file matches its --path globs")
	}
	names := make([]string, 0, len(entries))
	for path := range entries {
		names = append(names, path)
	}
	sort.Strings(names)
	for _, path := range names {
		field(h, path, entries[path])
	}
	return hex.EncodeToString(h.Sum(nil)), nil
}

func split(out []byte) []string {
	text := strings.TrimSuffix(string(out), "\x00")
	if text == "" {
		return nil
	}
	return strings.Split(text, "\x00")
}
