package main

import (
	"encoding/json"
	"errors"
	"os"
	"os/exec"
	"path/filepath"
	"slices"
	"sort"
	"strings"
	"time"
)

// keyVersion changes whenever the meaning of a pass changes, so old passes are never trusted.
const keyVersion = "once/2"

const (
	maxAge    = 14 * 24 * time.Hour // what a trace cannot see (the date, the kernel) gets a fresh look
	maxPasses = 8                   // per check: enough to switch between a few branches
	maxChecks = 300                 // per repository
)

// pass is one remembered run: these facts held, and the check passed.
type pass struct {
	Version string      `json:"version"`
	Name    string      `json:"name"`
	Argv    []string    `json:"argv"`
	Root    string      `json:"root"`
	Facts   [][2]string `json:"facts"`
	Passed  []string    `json:"passed,omitempty"` // once each: files; once commits: branch tips
	End     bool        `json:"end"`              // a half-written file has none

	file string
	at   time.Time
}

// memory holds the passes of one check. It lives in the git directory all worktrees share: never
// committed, gone with the clone, and nothing runs to keep it.
type memory struct {
	place *place
	dir   string
	o     options
	env   []string
}

// passedOn is the environment a check gets, all of it part of the key. Anything else is left out,
// so a variable nobody listed cannot change a verdict unseen.
var passedOn = map[string]bool{
	"PATH": true, "HOME": true, "USER": true, "LOGNAME": true, "SHELL": true, "TZ": true, "TZDIR": true,
	"LANG": true, "LANGUAGE": true, "LOCALE_ARCHIVE": true, "TERM": true, "COLORTERM": true, "NO_COLOR": true, "FORCE_COLOR": true,
	"LD_LIBRARY_PATH": true, "SOURCE_DATE_EPOCH": true, "SSL_CERT_FILE": true, "NIX_SSL_CERT_FILE": true, "JAVA_HOME": true,
}

var passedOnPrefix = []string{"LC_", "XDG_", "GIT_", "GO", "CGO_", "NODE_", "BUN_", "NPM_CONFIG_", "npm_config_", "DART_", "PUB_", "FLUTTER_", "DOTNET_", "HELM_", "DIENE_"}

func environment(o options) []string {
	var env []string
	for _, kv := range os.Environ() {
		name, _, _ := strings.Cut(kv, "=")
		keep := passedOn[name] || slices.Contains(o.envs, name) ||
			slices.ContainsFunc(passedOnPrefix, func(p string) bool { return strings.HasPrefix(name, p) })
		if keep {
			env = append(env, kv)
		}
	}
	sort.Strings(env)
	return env
}

func openMemory(o options, argv []string) (*memory, error) {
	p, err := findPlace()
	if err != nil {
		return nil, err
	}
	cwd, err := os.Getwd()
	if err != nil {
		return nil, err
	}
	cwd, err = filepath.EvalSymlinks(cwd)
	if err != nil {
		return nil, err
	}
	program, err := exec.LookPath(argv[0])
	if err != nil {
		return nil, err
	}
	m := &memory{place: p, o: o, env: environment(o)}
	portable := func(in []string) []string {
		out := make([]string, len(in))
		for i, s := range in {
			out[i] = strings.ReplaceAll(s, p.root+"/", "\x00root/")
		}
		return out
	}
	key, err := sumOf([]any{keyVersion, version, o.mode, o.name, portable(argv), portable([]string{program})[0], p.name(cwd), portable(m.env), o.paths, o.owns, o.offline})
	if err != nil {
		return nil, err
	}
	m.dir = filepath.Join(p.common, "once", key[:40])
	return m, nil
}

func clearMemory() error {
	p, err := findPlace()
	if err != nil {
		return err
	}
	return os.RemoveAll(filepath.Join(p.common, "once"))
}

func readPasses(dir string) []pass {
	entries, err := os.ReadDir(dir)
	if err != nil {
		return nil
	}
	var all []pass
	for _, e := range entries {
		if !strings.HasSuffix(e.Name(), ".json") {
			continue
		}
		file := filepath.Join(dir, e.Name())
		info, err := os.Stat(file)
		if err != nil || time.Since(info.ModTime()) > maxAge || time.Until(info.ModTime()) > time.Minute {
			_ = os.Remove(file)
			continue
		}
		body, err := os.ReadFile(file)
		if err != nil {
			continue
		}
		p := pass{file: file, at: info.ModTime()}
		if json.Unmarshal(body, &p) != nil || !p.End || p.Version != keyVersion || len(p.Facts) == 0 {
			_ = os.Remove(file)
			continue
		}
		all = append(all, p)
	}
	sort.Slice(all, func(i, j int) bool { return all[i].at.After(all[j].at) })
	return all
}

func (m *memory) passes() []pass { return readPasses(m.dir) }

func (m *memory) stampFile() string {
	sum, _ := sumOf([]string{m.place.root})
	return filepath.Join(m.dir, sum[:16]+".stamps")
}

func (m *memory) surveyor() *surveyor {
	known := map[string]stamp{}
	if body, err := os.ReadFile(m.stampFile()); err == nil {
		if json.Unmarshal(body, &known) != nil {
			known = map[string]stamp{}
		}
	}
	return newSurveyor(m.place, known)
}

// holds reports whether every fact of the pass is true right now.
func (m *memory) holds(p pass, s *surveyor) bool {
	index := ""
	for _, f := range p.Facts {
		name, want := f[0], f[1]
		if strings.HasPrefix(want, "index ") {
			if index == "" {
				var err error
				if index, err = m.place.index(); err != nil {
					return false
				}
			}
			if index != want {
				return false
			}
			continue
		}
		listed := name != "/" && strings.HasSuffix(name, "/")
		if got, err := s.fact(m.place.path(name), listed); err != nil || got != want {
			return false
		}
		// A path outside the repository may have been found from the worktree ("../shared") or by its
		// full name. In another worktree both have to give the same.
		if filepath.IsAbs(name) && p.Root != m.place.root {
			rel, err := filepath.Rel(p.Root, name)
			if err != nil {
				return false
			}
			if got, err := s.fact(filepath.Join(m.place.root, rel), listed); err != nil || got != want {
				return false
			}
		}
	}
	return true
}

// keep stores a pass; best effort, because one that is not stored only makes the next run slower.
func (m *memory) keep(facts [][2]string, passed []string, s *surveyor) {
	p := pass{Version: keyVersion, Name: m.o.name, Argv: m.o.argv, Root: m.place.root, Facts: facts, Passed: passed, End: true}
	if len(facts) == 0 {
		return
	}
	id, err := sumOf([]any{m.place.root, facts, passed})
	if err != nil || os.MkdirAll(m.dir, 0o755) != nil {
		return
	}
	body, err := canonical(p)
	if err != nil || writeFile(filepath.Join(m.dir, id[:40]+".json"), body) != nil {
		return
	}
	m.keepStamps(s)
	all := m.passes()
	for _, old := range all[min(maxPasses, len(all)):] {
		_ = os.Remove(old.file)
	}
	prune(filepath.Dir(m.dir))
}

func (m *memory) keepStamps(s *surveyor) {
	if body, err := canonical(s.fresh); err == nil {
		_ = writeFile(m.stampFile(), body)
	}
}

// writeFile replaces the file in one step.
func writeFile(path string, body []byte) error {
	tmp, err := os.CreateTemp(filepath.Dir(path), ".tmp-*")
	if err != nil {
		return err
	}
	_, writeErr := tmp.Write(body)
	if err := errors.Join(writeErr, tmp.Close()); err != nil {
		_ = os.Remove(tmp.Name())
		return err
	}
	if err := os.Rename(tmp.Name(), path); err != nil {
		_ = os.Remove(tmp.Name())
		return err
	}
	return nil
}

func prune(root string) {
	entries, err := os.ReadDir(root)
	if err != nil || len(entries) <= maxChecks {
		return
	}
	type aged struct {
		name string
		at   time.Time
	}
	var all []aged
	for _, e := range entries {
		if info, err := e.Info(); err == nil {
			all = append(all, aged{e.Name(), info.ModTime()})
		}
	}
	sort.Slice(all, func(i, j int) bool { return all[i].at.After(all[j].at) })
	for _, a := range all[min(maxChecks, len(all)):] {
		_ = os.RemoveAll(filepath.Join(root, a.name))
	}
}
