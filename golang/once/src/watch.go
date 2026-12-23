package main

import (
	"errors"
	"fmt"
	"io"
	"os"
	"os/exec"
	"os/signal"
	"path/filepath"
	"regexp"
	"strings"
	"syscall"
	"time"
)

// strace is the tracer's path; the Nix package sets it. Empty (macOS) means nothing can be traced,
// so every check runs in full.
var strace = ""

// lingers is how long a run may leave processes behind before the trace lets go of them.
const lingers = 3 * time.Second

// input is one path the command depends on.
type input struct {
	there  bool // it was there when first looked at
	listed bool
	config bool // read by a process that was not told to judge it (once each)
}

// watcher folds the trace into inputs. What the run made itself is output, not input.
type watcher struct {
	place   *place
	own     []string // folders of this run, and the tool's own caches
	inputs  map[string]*input
	made    map[string]bool
	why     map[string]bool // reasons not to remember this run
	judged  map[string]bool // once each: the files the command was given
	argvs   map[int]map[string]bool
	reader  *reader
	offline bool
	streams map[string]bool // where this program's own output goes
	git     bool            // once commits: the history itself is covered by commit ids
}

func newWatcher(p *place, own []string) *watcher {
	w := &watcher{place: p, own: own, inputs: map[string]*input{}, made: map[string]bool{}, why: map[string]bool{}, argvs: map[int]map[string]bool{}}
	w.streams = map[string]bool{}
	for _, fd := range []string{"1", "2"} {
		if to, err := os.Readlink("/proc/self/fd/" + fd); err == nil {
			w.streams[to] = true
		}
	}
	w.reader = newReader(w.event)
	w.reader.cwd, _ = os.Getwd()
	return w
}

// told reports whether this process has the file among its arguments.
func (w *watcher) told(proc int, path string) bool {
	if proc == 0 {
		return false
	}
	set := w.argvs[proc]
	if set == nil {
		set = map[string]bool{}
		p := w.reader.all[proc-1]
		for _, a := range p.Argv {
			if !filepath.IsAbs(a) {
				a = p.Dir + "/" + a
			}
			set[filepath.Clean(a)] = true
		}
		w.argvs[proc] = set
	}
	return set[path]
}

func (w *watcher) refuse(format string, args ...any) { w.why[fmt.Sprintf(format, args...)] = true }

func (w *watcher) ours(path string) bool {
	for _, dir := range w.own {
		if under(path, dir) {
			return true
		}
	}
	for at := path; at != "/" && at != "."; at = filepath.Dir(at) {
		if w.made[at] {
			return true
		}
	}
	return false
}

// processView leads back to any folder through /proc, past what the trace names.
var processView = regexp.MustCompile(`^/proc/[^/]+/(task/[^/]+/)?(cwd|root)(/|$)`)

func (w *watcher) event(e event) {
	if e.Kind == opaque {
		w.refuse("%s", e.Path)
		return
	}
	s := surveyor{}
	path, _ := s.settle(e.Path)
	switch {
	case under(path, "/proc"):
		if processView.MatchString(path) {
			w.refuse("it read through %s", path)
		}
		return
	case under(path, "/sys"), under(path, "/dev") && !under(path, "/dev/shm"):
		return
	case under(path, "/nix/store"), w.streams[path]:
		return
	case under(path, filepath.Join(w.place.common, "once")):
		return
	}
	// An object's name fixes its content; what is reachable is decided by the refs and the index.
	if objects := filepath.Join(w.place.common, "objects"); under(path, objects) && !under(path, objects+"/info") {
		return
	}
	if w.git && w.history(path) {
		return
	}
	if w.ours(path) {
		return
	}
	switch e.Kind {
	case service:
		if path != "/var/run/nscd/socket" && path != "/run/nscd/socket" {
			w.refuse("it talked to a service (%s)", path)
		}
		return
	case remove:
		return // the look before it is the input; the file being gone shows afterwards
	case create:
		// Making a file it had looked for is fine only if the look is still true afterwards.
		w.made[path] = true
		return
	case ensure:
		if in := w.inputs[path]; in != nil && !in.there {
			w.made[path] = true
			return
		}
	}
	in := w.inputs[path]
	there := e.Kind != missing
	if in == nil {
		in = &input{there: there}
		w.inputs[path] = in
	} else if in.there != there {
		w.refuse("%s came or went while it ran", path)
	}
	if e.Kind == list {
		in.listed = true
	}
	if w.judged[path] && there && !w.told(e.Proc, path) {
		in.config = true
	}
}

// history is the part of the git directory that only says which commits exist.
func (w *watcher) history(path string) bool {
	for _, dir := range []string{w.place.gitDir, w.place.common} {
		for _, name := range []string{"HEAD", "ORIG_HEAD", "FETCH_HEAD", "refs", "logs", "packed-refs", "index", "objects"} {
			if at := filepath.Join(dir, name); under(path, at) && !under(path, filepath.Join(dir, "refs/replace")) {
				return true
			}
		}
	}
	return false
}

// outcome is a finished run. facts is nil when it cannot be remembered.
type outcome struct {
	code  int
	facts [][2]string
	seen  *surveyor
	why   []string
}

// watch runs the command under the tracer and returns what its verdict stands on.
func (w *watcher) watch(argv, env []string, dir string) (outcome, error) {
	// The mark's change time comes from the same clock as every file's: what is not older than the
	// mark may have changed while the command ran.
	mark := filepath.Join(dir, "mark")
	if err := os.WriteFile(mark, nil, 0o600); err != nil {
		return outcome{}, err
	}
	info, err := os.Lstat(mark)
	if err != nil {
		return outcome{}, err
	}
	began, ok := stampOf(info)
	if !ok {
		return outcome{}, errors.New("no change times on this system")
	}
	index, err := w.place.tracked()
	if err != nil {
		return outcome{}, err
	}
	code, err := w.trace(argv, env, dir)
	if err != nil {
		return outcome{}, err
	}
	out := outcome{code: code}
	if code == 0 {
		out.facts, out.seen = w.settle(began.Ctime, index)
	}
	out.why = sorted(w.why)
	if len(out.why) > 0 {
		out.facts = nil
	}
	return out, nil
}

func (w *watcher) trace(argv, env []string, dir string) (int, error) {
	if strace == "" {
		return 0, errors.New("there is no tracer on this system")
	}
	// A traced process cannot be traced again.
	if status, err := os.ReadFile("/proc/self/status"); err != nil || !strings.Contains(string(status), "TracerPid:\t0\n") {
		return 0, errors.New("it already runs under a tracer")
	}
	name := filepath.Join(dir, "trace")
	file, err := os.OpenFile(name, os.O_CREATE|os.O_EXCL|os.O_RDONLY, 0o600)
	if err != nil {
		return 0, err
	}
	defer file.Close()
	args := append(append([]string{}, straceArgs...), "-e", "inject=io_uring_setup:error=ENOSYS", "-o", name, "--")
	argv, stderr, err := handover(argv, w.offline)
	if err != nil {
		return 0, err
	}
	defer stderr.Close()
	cmd := exec.Command(strace, append(args, argv...)...)
	cmd.Env, cmd.Stdout, cmd.ExtraFiles = env, os.Stdout, []*os.File{stderr}
	if err := cmd.Start(); err != nil {
		return 0, err
	}
	stop := forward(func(s os.Signal) { _ = cmd.Process.Signal(s) })
	defer stop()
	log := &tail{file: file, over: w.reader.over, ended: make(chan struct{})}
	done := make(chan error, 1)
	go func() { done <- w.reader.read(log) }()
	waitErr := cmd.Wait()
	close(log.ended)
	if err := <-done; err != nil {
		return 0, err
	}
	if w.reader.starts < 2 {
		// The tracer writes the start of the command before the command goes on: it never ran.
		return 0, errors.New("the command cannot be traced here")
	}
	if !w.reader.over() {
		w.refuse("it left a process running")
	}
	return exitCode(waitErr), nil
}

// tail reads a log that is still being written, until every traced process has ended, or for a short
// while after the command has.
type tail struct {
	file  *os.File
	over  func() bool
	ended chan struct{}
	last  time.Time
}

func (t *tail) Read(buf []byte) (int, error) {
	for {
		n, err := t.file.Read(buf)
		if n > 0 || err != nil && err != io.EOF {
			return n, err
		}
		if t.over() {
			return 0, io.EOF
		}
		select {
		case <-t.ended:
			if t.last.IsZero() {
				t.last = time.Now().Add(lingers)
				continue
			}
			if info, err := t.file.Stat(); err != nil || info.Size() == 0 || time.Now().After(t.last) {
				return 0, io.EOF
			}
		default:
		}
		time.Sleep(2 * time.Millisecond)
	}
}

// settle checks, after the run, that every input still is what the command saw, and returns the
// facts. One doubt is enough to remember nothing.
func (w *watcher) settle(began int64, index string) ([][2]string, *surveyor) {
	s := newSurveyor(w.place, nil)
	facts := make([][2]string, 0, len(w.inputs))
	for _, path := range sorted(w.inputs) {
		in := w.inputs[path]
		if path == w.place.index {
			after, err := w.place.tracked()
			if err != nil || after != index {
				w.refuse("git's index changed while it ran")
			}
			facts = append(facts, [2]string{w.place.name(path), index})
			continue
		}
		fact, err := s.fact(path, in.listed)
		if err != nil {
			w.refuse("%v", err)
			return nil, nil
		}
		// Through links it ends in "absent" when they lead nowhere.
		if in.there == strings.HasSuffix(fact, absent) {
			w.refuse("%s came or went while it ran", path)
			continue
		}
		if in.listed && !strings.Contains(fact, "folder ") {
			// A git-special or store path: nothing to list.
			if !strings.HasSuffix(fact, fixed) {
				w.refuse("%s could not be listed again", path)
			}
		}
		name := w.place.name(path)
		if in.listed {
			name += "/"
		}
		facts = append(facts, [2]string{name, fact})
	}
	// Looked at once more now that everything has been read: a file that changed while the facts were
	// taken shows as well.
	for path, was := range s.infos {
		info, err := os.Lstat(path)
		if was == nil {
			if err == nil {
				w.refuse("%s came while it ran", path)
			}
			continue
		}
		if err != nil {
			w.refuse("%s went while it ran", path)
			continue
		}
		st, ok := stampOf(info)
		if !ok || st.Ctime < began {
			continue
		}
		// A folder's change time also moves when something is made inside it. That matters only when
		// its entries were read; a folder that was itself moved or replaced has an old entry time.
		if info.IsDir() && !s.latest[path] && st.Mtime >= began {
			continue
		}
		w.refuse("%s changed while it ran", path)
	}
	return facts, s
}

// name writes a path the same way in every worktree of the repository.
func (p *place) name(path string) string {
	switch {
	case path == p.root:
		return "."
	case path == p.index:
		return "@index"
	case under(path, p.gitDir) && p.gitDir != p.common:
		return "@worktree" + path[len(p.gitDir):]
	case under(path, p.common):
		return "@git" + path[len(p.common):]
	case under(path, p.root):
		return path[len(p.root)+1:]
	}
	return path
}

func (p *place) path(name string) string {
	name = strings.TrimSuffix(name, "/")
	switch {
	case name == ".":
		return p.root
	case name == "@index":
		return p.index
	case strings.HasPrefix(name, "@worktree"):
		return p.gitDir + name[len("@worktree"):]
	case strings.HasPrefix(name, "@git"):
		return p.common + name[len("@git"):]
	case strings.HasPrefix(name, "/"):
		return name
	case name == "":
		return "/"
	}
	return p.root + "/" + name
}

func forward(send func(os.Signal)) func() {
	signals := make(chan os.Signal, 4)
	signal.Notify(signals, os.Interrupt, syscall.SIGTERM, syscall.SIGHUP)
	go func() {
		for s := range signals {
			send(s)
		}
	}()
	return func() { signal.Stop(signals); close(signals) }
}

func exitCode(err error) int {
	var exit *exec.ExitError
	if errors.As(err, &exit) {
		if status, ok := exit.Sys().(syscall.WaitStatus); ok && status.Signaled() {
			return 128 + int(status.Signal())
		}
		return exit.ExitCode()
	}
	if err != nil {
		return 1
	}
	return 0
}
