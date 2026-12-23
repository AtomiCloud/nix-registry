package main

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"slices"
	"strings"
)

// filesMark separates the command from the file names a hook runner appends.
const filesMark = "{files}"

// everything is the range that means "all history": the one a scanner uses when given none.
const everything = "--full-history --all"

// maxRange keeps the range below Linux's 128 KiB limit for one argument.
const maxRange = 120 * 1024

// maxPassed is how many files or branch tips one pass lists.
const maxPassed = 20000

// plain runs the command as if once were not there.
func plain(argv []string) int {
	cmd := exec.Command(argv[0], argv[1:]...)
	cmd.Stdin, cmd.Stdout, cmd.Stderr = os.Stdin, os.Stdout, os.Stderr
	if err := cmd.Start(); err != nil {
		fmt.Fprintf(os.Stderr, "❌ once: could not start %s: %v\n", argv[0], err)
		return 127
	}
	defer forward(func(s os.Signal) { _ = cmd.Process.Signal(s) })()
	return exitCode(cmd.Wait())
}

// doubt explains why a pass is not remembered. The check itself has run in full.
func doubt(o options, why ...string) {
	more := ""
	if len(why) > 1 {
		more = fmt.Sprintf(" (and %d more reasons)", len(why)-1)
	}
	fmt.Fprintf(os.Stderr, "⚠️ once: %s will run again next time: %s%s\n", o.name, why[0], more)
}

// traced runs argv under the tracer. When that is not possible the command runs plainly.
func (m *memory) traced(argv []string, set func(*watcher)) (outcome, *watcher) {
	tmp, err := os.MkdirTemp("", "once-")
	if err != nil {
		return outcome{code: plain(argv), why: []string{err.Error()}}, nil
	}
	defer os.RemoveAll(tmp)
	if tmp, err = filepath.EvalSymlinks(tmp); err != nil {
		return outcome{code: plain(argv), why: []string{err.Error()}}, nil
	}
	own := []string{tmp}
	for _, dir := range m.o.owns {
		if !filepath.IsAbs(dir) {
			dir = filepath.Join(m.place.root, dir)
		}
		own = append(own, filepath.Clean(dir))
	}
	w := newWatcher(m.place, own)
	w.offline = m.o.offline
	if set != nil {
		set(w)
	}
	work := filepath.Join(tmp, "tmp")
	if err := os.Mkdir(work, 0o700); err != nil {
		return outcome{code: plain(argv), why: []string{err.Error()}}, nil
	}
	env := append(slices.Clone(m.env), "TMPDIR="+work, "TMP="+work, "TEMP="+work)
	out, err := w.watch(argv, env, tmp)
	if err != nil {
		// It has not run: a tracer that cannot start never starts the command either.
		return outcome{code: plain(argv), why: []string{err.Error()}}, nil
	}
	return out, w
}

func runFiles(o options) int {
	m, err := openMemory(o, o.argv)
	if err != nil {
		doubt(o, err.Error())
		return plain(o.argv)
	}
	s := m.surveyor()
	for _, p := range m.passes() {
		if m.holds(p, s) {
			m.freshen(s)
			fmt.Printf("✅ %s: nothing it reads changed since it last passed\n", o.name)
			return 0
		}
	}
	out, _ := m.traced(o.argv, nil)
	m.finish(out, nil)
	return out.code
}

func (m *memory) finish(out outcome, passed []string) {
	if out.code != 0 {
		return
	}
	if out.facts == nil {
		doubt(m.o, out.why...)
		return
	}
	m.keep(out.facts, passed, out.seen)
}

// freshen saves stamps that were too young last time, so the next look reads no file at all.
func (m *memory) freshen(s *surveyor) {
	for path, now := range s.fresh {
		if s.known[path] != now {
			m.keepStamps(s)
			return
		}
	}
}

// standing are the passes whose facts hold now, and everything they cover.
func (m *memory) standing(s *surveyor) ([]pass, map[string]bool) {
	var hold []pass
	covered := map[string]bool{}
	for _, p := range m.passes() {
		if !m.holds(p, s) {
			continue
		}
		hold = append(hold, p)
		for _, id := range p.Passed {
			covered[id] = true
		}
	}
	return hold, covered
}

// extend stores a pass on top of the ones that still stand, as one: all their facts hold together.
func (m *memory) extend(out outcome, passed map[string]bool) {
	if out.code != 0 {
		return
	}
	if out.facts == nil {
		doubt(m.o, out.why...)
		return
	}
	facts := map[string]string{}
	for _, f := range out.facts {
		facts[f[0]] = f[1]
	}
	again := newSurveyor(m.place, out.seen.fresh)
	hold, covered := m.standing(again)
	var merged []pass
	for _, p := range hold {
		if p.Root != m.place.root || len(covered)+len(passed) > maxPassed {
			continue
		}
		for _, f := range p.Facts {
			facts[f[0]] = f[1]
		}
		for _, id := range p.Passed {
			passed[id] = true
		}
		merged = append(merged, p)
	}
	all := make([][2]string, 0, len(facts))
	for _, name := range sorted(facts) {
		all = append(all, [2]string{name, facts[name]})
	}
	for k, v := range out.seen.fresh {
		again.fresh[k] = v
	}
	m.keep(all, sorted(passed), again)
	kept := m.passes()
	for _, p := range merged {
		if len(kept) > 0 && kept[0].file != p.file {
			_ = os.Remove(p.file)
		}
	}
}

// runEach is for a check that judges every file by itself, such as a formatter: it runs the command
// on just the files that have not passed yet under the same command and config.
func runEach(o options) int {
	at := slices.Index(o.argv, filesMark)
	command, files := o.argv[:at], o.argv[at+1:]
	full := slices.Concat(command, files)
	if len(files) == 0 {
		return plain(full)
	}
	m, err := openMemory(o, command)
	if err != nil {
		doubt(o, err.Error())
		return plain(full)
	}
	s := m.surveyor()
	_, passed := m.standing(s)
	paths := map[string]string{} // file as given -> absolute
	for _, file := range files {
		path, err := filepath.Abs(file)
		if err != nil {
			return plain(full)
		}
		paths[file] = path
	}
	var left []string
	for _, file := range files {
		if id, err := m.fileID(s, paths[file]); err != nil || !passed[id] {
			left = append(left, file)
		}
	}
	if len(left) == 0 {
		m.freshen(s)
		fmt.Printf("✅ %s: none of %d files changed since they last passed\n", o.name, len(files))
		return 0
	}
	judged := map[string]bool{}
	for _, file := range left {
		judged[paths[file]] = true
	}
	out, w := m.traced(slices.Concat(command, left), func(w *watcher) { w.judged = judged })
	if out.code != 0 || out.facts == nil {
		m.finish(out, nil)
		return out.code
	}
	// A judged file is its own entry, unless it also decides about others: another program read it, or
	// its name was also looked for in other folders, as tools do to find their config.
	lookedFor := map[string]bool{}
	for path := range w.inputs {
		if !judged[path] {
			lookedFor[filepath.Base(path)] = true
		}
	}
	var config [][2]string
	for _, f := range out.facts {
		if path := m.place.path(f[0]); !judged[path] || w.inputs[path].config || lookedFor[filepath.Base(path)] {
			config = append(config, f)
		}
	}
	// What --path names counts for every file, also when this run did not look at it.
	for _, spec := range o.paths {
		facts, err := m.everythingIn(out.seen, filepath.Join(m.place.root, spec))
		if err != nil {
			doubt(o, err.Error())
			return 0
		}
		config = append(config, facts...)
	}
	fresh := map[string]bool{}
	for path := range judged {
		if id, err := m.fileID(out.seen, path); err == nil {
			fresh[id] = true
		}
	}
	out.facts = config
	m.extend(out, fresh)
	return 0
}

// everythingIn gives the facts of a file, or of a folder with all that is in it.
func (m *memory) everythingIn(s *surveyor, path string) ([][2]string, error) {
	fact, err := s.fact(path, false)
	if err != nil || fact != "folder" {
		return [][2]string{{m.place.name(path), fact}}, err
	}
	if fact, err = s.fact(path, true); err != nil {
		return nil, err
	}
	facts := [][2]string{{m.place.name(path) + "/", fact}}
	entries, err := os.ReadDir(path)
	if err != nil {
		return nil, err
	}
	for _, e := range entries {
		inside, err := m.everythingIn(s, filepath.Join(path, e.Name()))
		if err != nil {
			return nil, err
		}
		facts = append(facts, inside...)
	}
	return facts, nil
}

func (m *memory) fileID(s *surveyor, path string) (string, error) {
	fact, err := s.fact(path, false)
	if err != nil {
		return "", err
	}
	id, err := sumOf([]string{m.place.name(path), fact})
	if err != nil {
		return "", err
	}
	return id[:40], nil
}

// runCommits checks only commits that no earlier pass of the same command covered. A commit never
// changes, so one that was clean stays clean under the same tool and the same rules.
func runCommits(o options) int {
	full := func() int { return plain(withRange(o.argv, everything)) }
	m, err := openMemory(o, o.argv)
	if err != nil {
		doubt(o, err.Error())
		return full()
	}
	// Read the tips before the run: a commit made while it runs is checked next time.
	out, err := git(m.place.root, "rev-parse", "--all", "HEAD")
	if err != nil {
		doubt(o, err.Error())
		return full()
	}
	tips := map[string]bool{}
	for _, id := range strings.Fields(string(out)) {
		tips[id] = true
	}
	s := m.surveyor()
	_, covered := m.standing(s)
	span := everything
	if len(covered) > 0 {
		seen := sorted(covered)
		left, err := git(m.place.root, append([]string{"rev-list", "--all", "--max-count=1", "--ignore-missing", "--not"}, seen...)...)
		if err != nil {
			doubt(o, err.Error())
			return full()
		}
		if len(left) == 0 {
			m.freshen(s)
			fmt.Printf("✅ %s: no commit since it last passed\n", o.name)
			return 0
		}
		if narrow := everything + " --ignore-missing --not " + strings.Join(seen, " "); len(narrow) <= maxRange {
			span = narrow
		}
	}
	result, _ := m.traced(withRange(o.argv, span), func(w *watcher) { w.git = true })
	m.extend(result, tips)
	return result.code
}

func withRange(argv []string, span string) []string {
	out := make([]string, len(argv))
	for i, a := range argv {
		out[i] = strings.ReplaceAll(a, "{range}", span)
	}
	return out
}
