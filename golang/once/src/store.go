package main

import (
	"errors"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"time"
)

// keep is how many passes one repository remembers; the oldest go first.
const keep = 500

// store holds the passes of one repository, shared by all its worktrees. It lives inside the git
// directory: never committed, gone with the clone, and nothing runs to keep it.
type store struct {
	root   string // this worktree
	common string // the git directory all worktrees share
	dir    string
}

func openStore() (*store, error) {
	out, err := git(".", "rev-parse", "--path-format=absolute", "--show-toplevel", "--git-common-dir")
	if err != nil {
		return nil, err
	}
	lines := strings.Split(strings.TrimSpace(string(out)), "\n")
	if len(lines) != 2 {
		return nil, errors.New("not inside a git worktree")
	}
	s := &store{root: lines[0], common: lines[1], dir: filepath.Join(lines[1], "once")}
	return s, nil
}

func clearStore() error {
	s, err := openStore()
	if err != nil {
		return err
	}
	return os.RemoveAll(s.dir)
}

func (s *store) has(key string) bool {
	path := filepath.Join(s.dir, key)
	if _, err := os.Stat(path); err != nil {
		return false
	}
	now := time.Now()
	_ = os.Chtimes(path, now, now)
	return true
}

func (s *store) put(key string) { s.write(key, "") }

func (s *store) set(key string) []string {
	body, err := os.ReadFile(filepath.Join(s.dir, key))
	if err != nil {
		return nil
	}
	text := string(body)
	// A half-written file has no end marker; treat it as nothing remembered.
	if !strings.HasSuffix(text, "\nend\n") {
		return nil
	}
	return strings.Fields(strings.TrimSuffix(text, "\nend\n"))
}

func (s *store) putSet(key string, fresh map[string]bool, known []string, limit int) {
	set := map[string]bool{}
	for id := range fresh {
		set[id] = true
	}
	// Keep the older ones too: a branch or a file may come back. Drop them once the list gets long.
	if len(known)+len(set) <= limit {
		for _, id := range known {
			set[id] = true
		}
	}
	s.write(key, strings.Join(sorted(set), "\n")+"\nend\n")
}

// write is atomic and best effort: a pass that cannot be remembered is only a slower next run.
func (s *store) write(key, body string) {
	if err := os.MkdirAll(s.dir, 0o755); err != nil {
		return
	}
	tmp, err := os.CreateTemp(s.dir, ".tmp-*")
	if err != nil {
		return
	}
	_, writeErr := tmp.WriteString(body)
	closeErr := tmp.Close()
	if writeErr != nil || closeErr != nil || os.Rename(tmp.Name(), filepath.Join(s.dir, key)) != nil {
		_ = os.Remove(tmp.Name())
		return
	}
	s.prune()
}

func (s *store) prune() {
	entries, err := os.ReadDir(s.dir)
	if err != nil || len(entries) <= keep {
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
	for _, a := range all[min(keep, len(all)):] {
		_ = os.Remove(filepath.Join(s.dir, a.name))
	}
}
