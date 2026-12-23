package main

import (
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"syscall"
	"testing"
	"time"
)

// repo is a real git repository plus a log, outside it, of every time the check really ran.
type repo struct {
	t   *testing.T
	dir string
	log string
	env []string
}

var binary, tracer string

func TestMain(m *testing.M) {
	dir, err := os.MkdirTemp("", "once")
	if err != nil {
		panic(err)
	}
	if tracer = os.Getenv("ONCE_TEST_STRACE"); tracer == "" {
		tracer, _ = exec.LookPath("strace")
	}
	binary = filepath.Join(dir, "once")
	if out, err := exec.Command("go", "build", "-ldflags", "-X main.strace="+tracer, "-o", binary, ".").CombinedOutput(); err != nil {
		panic(string(out))
	}
	code := m.Run()
	_ = os.RemoveAll(dir)
	os.Exit(code)
}

func newRepo(t *testing.T) *repo {
	t.Helper()
	if runtime.GOOS != "linux" {
		t.Skip("nothing is traced, so nothing is remembered on this system")
	}
	if tracer == "" {
		t.Fatal("strace is needed: these tests are what proves the tool")
	}
	return plainRepo(t)
}

func plainRepo(t *testing.T) *repo {
	base := t.TempDir()
	r := &repo{t: t, dir: filepath.Join(base, "repo"), log: filepath.Join(t.TempDir(), "runs")}
	if err := os.Mkdir(r.dir, 0o755); err != nil {
		t.Fatal(err)
	}
	r.git("init", "-q", "-b", "main")
	r.write("src/a.txt", "good\n")
	r.write("src/b.txt", "good\n")
	r.write("docs/c.txt", "good\n")
	r.write(".gitignore", "ignored/\n")
	r.commit("first")
	return r
}

func (r *repo) command(name string, args ...string) *exec.Cmd {
	cmd := exec.Command(name, args...)
	cmd.Dir = r.dir
	for _, kv := range os.Environ() {
		if !strings.HasPrefix(kv, "CI=") && !strings.HasPrefix(kv, "ONCE") && !strings.HasPrefix(kv, "GIT_") {
			cmd.Env = append(cmd.Env, kv)
		}
	}
	cmd.Env = append(cmd.Env, "LOG="+r.log, "GIT_CONFIG_GLOBAL=/dev/null", "GIT_CONFIG_SYSTEM=/dev/null",
		"GIT_AUTHOR_NAME=t", "GIT_AUTHOR_EMAIL=t@example.com", "GIT_COMMITTER_NAME=t", "GIT_COMMITTER_EMAIL=t@example.com")
	cmd.Env = append(cmd.Env, r.env...)
	return cmd
}

func (r *repo) git(args ...string) string {
	r.t.Helper()
	out, err := r.command("git", args...).CombinedOutput()
	if err != nil {
		r.t.Fatalf("git %v: %v\n%s", args, err, out)
	}
	return strings.TrimSpace(string(out))
}

func (r *repo) path(name string) string { return filepath.Join(r.dir, name) }

func (r *repo) write(path, body string) {
	r.t.Helper()
	full := r.path(path)
	if err := os.MkdirAll(filepath.Dir(full), 0o755); err != nil {
		r.t.Fatal(err)
	}
	if err := os.WriteFile(full, []byte(body), 0o644); err != nil {
		r.t.Fatal(err)
	}
}

func (r *repo) commit(message string) {
	r.t.Helper()
	r.git("add", "-A")
	r.git("commit", "-q", "--allow-empty", "-m", message)
}

// start gives the command; the log is handed over as the check's own, not an input.
func (r *repo) start(args []string) *exec.Cmd {
	if len(args) > 1 && (args[0] == "files" || args[0] == "each" || args[0] == "commits") {
		args = append([]string{args[0], "--env", "LOG", "--own", filepath.Dir(r.log)}, args[1:]...)
	}
	// Change times move in clock ticks; a write in the tick the run starts in counts as "during".
	time.Sleep(12 * time.Millisecond)
	return r.command(binary, args...)
}

func (r *repo) once(args ...string) int {
	r.t.Helper()
	cmd := r.start(args)
	out, err := cmd.CombinedOutput()
	r.t.Logf("once %v\n%s", args, out)
	if err != nil && cmd.ProcessState == nil {
		r.t.Fatal(err)
	}
	return cmd.ProcessState.ExitCode()
}

func (r *repo) runs() int {
	body, _ := os.ReadFile(r.log)
	return strings.Count(string(body), "\n")
}

// expect runs once and asserts both the verdict and whether the check really ran.
func (r *repo) expect(what string, code int, ran bool, args ...string) {
	r.t.Helper()
	before := r.runs()
	got := r.once(args...)
	if got != code {
		r.t.Fatalf("%s: exit %d, want %d", what, got, code)
	}
	if did := r.runs() > before; did != ran {
		r.t.Fatalf("%s: ran=%v, want %v", what, did, ran)
	}
}

func sh(script string) []string {
	return []string{"files", "--", "sh", "-c", `echo run >>"$LOG"; ` + script}
}

// The check fails when any file under src holds the word BAD.
var files = sh(`! grep -rq BAD src`)

func TestPassIsRememberedAndAFaultIsStillCaught(t *testing.T) {
	r := newRepo(t)
	r.expect("first", 0, true, files...)
	r.expect("again", 0, false, files...)
	r.write("src/a.txt", "BAD\n")
	r.expect("planted fault", 1, true, files...)
	r.expect("planted fault again", 1, true, files...)
	r.commit("fault committed")
	r.expect("committed fault", 1, true, files...)
	r.write("src/a.txt", "good\n")
	r.expect("changed back", 0, false, files...)
	r.commit("fixed")
	r.expect("commit of known content", 0, false, files...)
}

func TestOnlyWhatItReadsCounts(t *testing.T) {
	r := newRepo(t)
	r.expect("first", 0, true, files...)
	r.write("docs/c.txt", "other\n")
	r.write("new.txt", "other\n")
	r.expect("edit elsewhere", 0, false, files...)
	now := time.Now()
	if err := os.Chtimes(r.path("src/a.txt"), now, now); err != nil {
		t.Fatal(err)
	}
	r.expect("only a new date", 0, false, files...)
}

func TestEveryKindOfChangeRunsAgain(t *testing.T) {
	cases := map[string]func(*repo){
		"edit":              func(r *repo) { r.write("src/a.txt", "new\n") },
		"staged edit":       func(r *repo) { r.write("src/a.txt", "new\n"); r.git("add", "-A") },
		"untracked file":    func(r *repo) { r.write("src/new.txt", "x\n") },
		"ignored file":      func(r *repo) { r.write("src/ignored/new.txt", "x\n") },
		"file in subfolder": func(r *repo) { r.write("src/deep/er/new.txt", "x\n") },
		"deleted file":      func(r *repo) { _ = os.Remove(r.path("src/a.txt")) },
		"renamed file":      func(r *repo) { r.git("mv", "src/a.txt", "src/z.txt") },
		"executable bit":    func(r *repo) { _ = os.Chmod(r.path("src/a.txt"), 0o755) },
		"file to symlink":   func(r *repo) { _ = os.Remove(r.path("src/a.txt")); _ = os.Symlink("b.txt", r.path("src/a.txt")) },
		"same size and dates kept": func(r *repo) {
			info, _ := os.Stat(r.path("src/a.txt"))
			r.write("src/a.txt", "gooD\n")
			_ = os.Chtimes(r.path("src/a.txt"), info.ModTime(), info.ModTime())
		},
		"new file with an old date": func(r *repo) {
			r.write("src/old.txt", "x\n")
			old := time.Now().Add(-1000 * time.Hour)
			_ = os.Chtimes(r.path("src/old.txt"), old, old)
		},
		"hidden by assume-unchanged": func(r *repo) {
			r.git("update-index", "--assume-unchanged", "src/a.txt")
			r.write("src/a.txt", "new\n")
		},
		"hidden by skip-worktree": func(r *repo) {
			r.git("update-index", "--skip-worktree", "src/a.txt")
			r.write("src/a.txt", "new\n")
		},
	}
	for name, change := range cases {
		t.Run(name, func(t *testing.T) {
			t.Parallel()
			r := newRepo(t)
			r.expect("first", 0, true, files...)
			change(r)
			r.expect(name, 0, true, files...)
			r.expect("again", 0, false, files...)
		})
	}
}

// Inputs nobody would have listed: the trace finds them.
func TestInputsOutsideTheRepositoryCount(t *testing.T) {
	for name, change := range map[string]func(r *repo, outside string){
		"a config that did not exist": func(r *repo, o string) { _ = os.WriteFile(o+"/local.props", []byte("x\n"), 0o644) },
		"a file a glob matches":       func(r *repo, o string) { _ = os.WriteFile(o+"/shared/deep/Dead.cs", []byte("x\n"), 0o644) },
		"a changed file":              func(r *repo, o string) { _ = os.WriteFile(o+"/shared/deep/a.cs", []byte("x\n"), 0o644) },
		"a config in the home folder": func(r *repo, o string) { _ = os.WriteFile(o+"/home/.toolrc", []byte("x\n"), 0o644) },
	} {
		t.Run(name, func(t *testing.T) {
			t.Parallel()
			r := newRepo(t)
			outside := filepath.Dir(r.dir)
			_ = os.MkdirAll(outside+"/shared/deep", 0o755)
			_ = os.MkdirAll(outside+"/home", 0o755)
			_ = os.WriteFile(outside+"/shared/deep/a.cs", []byte("1\n"), 0o644)
			r.env = []string{"HOME=" + outside + "/home"}
			check := sh(`test -e ../local.props; cat ~/.toolrc 2>/dev/null; find ../shared -name '*.cs' | xargs cat >/dev/null`)
			r.expect("first", 0, true, check...)
			r.expect("again", 0, false, check...)
			change(r, outside)
			r.expect(name, 0, true, check...)
			r.expect("again", 0, false, check...)
		})
	}
}

func TestLinksAreFollowed(t *testing.T) {
	r := newRepo(t)
	r.write("real/one.txt", "1\n")
	r.write("real/two.txt", "2\n")
	_ = os.Symlink("real", r.path("dir"))
	_ = os.Symlink("one.txt", r.path("real/link"))
	check := sh(`cat dir/link dir/../docs/c.txt >/dev/null`)
	r.expect("first", 0, true, check...)
	r.expect("again", 0, false, check...)
	r.write("real/one.txt", "new\n")
	r.expect("target edited", 0, true, check...)
	_ = os.Remove(r.path("real/link"))
	_ = os.Symlink("two.txt", r.path("real/link"))
	r.expect("link points elsewhere", 0, true, check...)
	r.write("other/link", "x\n")
	_ = os.Remove(r.path("dir"))
	_ = os.Symlink("other", r.path("dir"))
	r.expect("folder link points elsewhere", 0, true, check...)
	r.expect("again", 0, false, check...)
}

func TestASubmoduleCounts(t *testing.T) {
	r, lib := newRepo(t), newRepo(t)
	r.git("-c", "protocol.file.allow=always", "submodule", "add", "-q", lib.dir, "src/lib")
	r.commit("submodule")
	r.expect("first", 0, true, files...)
	r.expect("again", 0, false, files...)
	r.write("src/lib/src/a.txt", "BAD\n")
	r.expect("fault inside the submodule", 1, true, files...)
}

func TestTheEnvironmentCounts(t *testing.T) {
	r := newRepo(t)
	check := []string{"files", "--env", "MODE", "--", "sh", "-c", `echo run >>"$LOG"; test "$MODE" != bad && test -z "$OTHER"`}
	r.expect("first", 0, true, check...)
	r.env = []string{"MODE=x"}
	r.expect("listed variable", 0, true, check...)
	r.expect("again", 0, false, check...)
	r.env = []string{"MODE=bad"}
	r.expect("listed variable makes it fail", 1, true, check...)
	r.env = []string{"MODE=x", "OTHER=y"}
	r.expect("a variable nobody listed is not handed over", 0, false, check...)
	r.env = []string{"MODE=x", "GOFLAGS=-tags=x"}
	r.expect("a language's own variable", 0, true, check...)
}

func TestTheProgramCounts(t *testing.T) {
	r := newRepo(t)
	bin, early := t.TempDir(), t.TempDir()
	tool := func(dir, body string) {
		if err := os.WriteFile(dir+"/tool", []byte("#!/bin/sh\necho run >>\"$LOG\"\n"+body+"\n"), 0o755); err != nil {
			t.Fatal(err)
		}
	}
	tool(bin, "exit 0")
	r.env = []string{"PATH=" + early + ":" + bin + ":" + os.Getenv("PATH")}
	direct, nested := []string{"files", "--", "tool"}, []string{"files", "--", "sh", "-c", "tool"}
	for _, check := range [][]string{direct, nested} {
		r.expect("first", 0, true, check...)
		r.expect("again", 0, false, check...)
	}
	tool(early, "exit 1")
	for _, check := range [][]string{direct, nested} {
		r.expect("another one is found first", 1, true, check...)
	}
	_ = os.Remove(early + "/tool")
	tool(bin, "exit 1")
	for _, check := range [][]string{direct, nested} {
		r.expect("the tool itself changed", 1, true, check...)
	}
}

func TestGitStateCounts(t *testing.T) {
	r := newRepo(t)
	tracked := sh(`! git ls-files | grep -q '^bad'`)
	r.expect("first", 0, true, tracked...)
	r.expect("again", 0, false, tracked...)
	now := time.Now()
	_ = os.Chtimes(r.path("src/a.txt"), now, now)
	r.git("status")
	r.expect("git only refreshed its dates", 0, false, tracked...)
	r.write("bad.txt", "x\n")
	r.expect("not tracked yet", 0, false, tracked...)
	r.git("add", "-A")
	r.expect("tracked now", 1, true, tracked...)

	head := sh(`git log -1 --format=%s | grep -qv BAD`)
	r.expect("first", 0, true, head...)
	r.commit("BAD message")
	r.expect("new commit", 1, true, head...)
}

// What passed by hand is not checked again by the hook of git commit, however the commit is made.
func TestTheCommitHookSharesPasses(t *testing.T) {
	r := newRepo(t)
	base := filepath.Dir(r.dir)
	r.git("worktree", "add", "-q", filepath.Join(base, "linked"))
	check := `echo run >>"$LOG"; ! git ls-files | grep -q ^bad && ! grep -rq BAD src`
	hook := "#!/bin/sh\nexec \"$ONCE_BINARY\" files --env LOG --own '" + filepath.Dir(r.log) + "' -- sh -c '" + check + "'\n"
	if err := os.WriteFile(r.path(".git/hooks/pre-commit"), []byte(hook), 0o755); err != nil {
		t.Fatal(err)
	}
	r.env = []string{"ONCE_BINARY=" + binary}
	for _, dir := range []string{r.dir, filepath.Join(base, "linked")} {
		r.dir = dir
		for name, args := range map[string][]string{
			"plain":    {"commit", "-q", "-m", "x"},
			"with -a":  {"commit", "-q", "-a", "-m", "x"},
			"one path": {"commit", "-q", "-m", "x", "src/a.txt"},
		} {
			r.write("src/a.txt", name+dir)
			r.git("add", "-A")
			r.expect("by hand", 0, true, sh(strings.TrimPrefix(check, `echo run >>"$LOG"; `))...)
			before := r.runs()
			time.Sleep(12 * time.Millisecond)
			r.git(args...)
			if r.runs() != before {
				t.Fatalf("%s in %s: the hook ran a check that had passed", name, dir)
			}
		}
	}
	r.write("bad.txt", "x")
	r.git("add", "-A")
	if err := r.command("git", "commit", "-q", "-m", "x").Run(); err == nil {
		t.Fatal("the hook let a fault through")
	}
}

// changeDuring edits the repository while the check runs; the check waits for it.
func (r *repo) changeDuring(change func(), check string) int {
	r.t.Helper()
	flag := r.log + ".flag"
	cmd := r.start(sh(`: >"` + flag + `.up"; while [ ! -e "` + flag + `" ]; do sleep 0.01; done; ` + check))
	if err := cmd.Start(); err != nil {
		r.t.Fatal(err)
	}
	for range 500 {
		if _, err := os.Stat(flag + ".up"); err == nil {
			break
		}
		time.Sleep(10 * time.Millisecond)
	}
	change()
	_ = os.WriteFile(flag, nil, 0o644)
	_ = cmd.Wait()
	_ = os.Remove(flag + ".up")
	_ = os.Remove(flag)
	return cmd.ProcessState.ExitCode()
}

// Each of these passes, and must not be remembered: the verdict may be about something that is gone.
func TestAChangeDuringTheRunIsNotRemembered(t *testing.T) {
	check := `! grep -rq BAD src`
	cases := map[string]func(*repo){
		"no change at all": func(r *repo) {},
		"swapped and put back": func(r *repo) {
			// woodson 1: the fault was there before, away during the check, and back after it.
			body, _ := os.ReadFile(r.path("src/a.txt"))
			_ = os.WriteFile(r.path("src/a.txt"), []byte("x\n"), 0o644)
			_ = os.WriteFile(r.path("src/a.txt"), body, 0o644)
		},
		"moved away and back": func(r *repo) {
			_ = os.Rename(r.path("src/a.txt"), r.path("a"))
			_ = os.Rename(r.path("a"), r.path("src/a.txt"))
		},
		"folder moved away and back": func(r *repo) {
			_ = os.Rename(r.path("src"), r.path("s"))
			_ = os.Rename(r.path("s"), r.path("src"))
		},
		"new file with an old date": func(r *repo) {
			// woodson 2
			r.write("src/old.txt", "x\n")
			old := time.Now().Add(-1000 * time.Hour)
			_ = os.Chtimes(r.path("src/old.txt"), old, old)
		},
	}
	for name, change := range cases {
		t.Run(name, func(t *testing.T) {
			t.Parallel()
			r := newRepo(t)
			if code := r.changeDuring(func() { change(r) }, check); code != 0 {
				t.Fatalf("exit %d", code)
			}
			before := r.runs()
			r.changeDuring(func() {}, check)
			if ran := r.runs() > before; ran != (name != "no change at all") {
				t.Fatalf("ran again: %v", ran)
			}
		})
	}
}

func TestARunThatChangesItsInputsIsNotRemembered(t *testing.T) {
	for name, script := range map[string]string{
		"appends":           `cat src/a.txt; echo more >>src/a.txt`,
		"rewrites":          `cat src/a.txt; echo more >src/a.txt`,
		"replaces":          `cat src/a.txt; echo more >src/n; mv src/n src/a.txt`,
		"deletes":           `cat src/a.txt; rm src/a.txt; echo x >src/a.txt`,
		"makes what it had": `test -e made || echo x >made`,
	} {
		t.Run(name, func(t *testing.T) {
			t.Parallel()
			r := newRepo(t)
			r.expect("first", 0, true, sh(script)...)
			r.expect("second", 0, true, sh(script)...)
		})
	}
}

func TestOutputIsNotAnInput(t *testing.T) {
	r := newRepo(t)
	check := sh(`cat src/a.txt >report; grep -q good report; T=$(mktemp); echo x >"$T"; cat "$T"; mkdir -p "$TMPDIR/d"; ls "$TMPDIR"`)
	r.expect("first", 0, true, check...)
	r.expect("again", 0, false, check...)
	r.write("report", "whatever\n")
	r.expect("its old output", 0, false, check...)
}

func TestWhatATraceCannotVouchForIsNotRemembered(t *testing.T) {
	r := newRepo(t)
	if err := syscall.Mkfifo(r.path("pipe"), 0o600); err != nil {
		t.Fatal(err)
	}
	for name, script := range map[string]string{
		"network":       `exec 3<>/dev/tcp/127.0.0.1/9 || true`,
		"through /proc": `cat /proc/self/cwd/src/a.txt`,
		"left running":  `sleep 30 >/dev/null 2>&1 & true`,
		"a pipe":        `test -p pipe`,
	} {
		check := []string{"files", "--name", name, "--", "bash", "-c", `echo run >>"$LOG"; ` + script}
		began := time.Now()
		r.expect(name, 0, true, check...)
		r.expect(name+" again", 0, true, check...)
		if time.Since(began) > 20*time.Second {
			t.Fatalf("%s: once waited for a process that was left behind", name)
		}
	}
}

func TestOfflineChecksAreRemembered(t *testing.T) {
	r := newRepo(t)
	check := []string{"files", "--offline", "--", "bash", "-c", `echo run >>"$LOG"; ! (exec 3<>/dev/tcp/127.0.0.1/9) 2>"$LOG.net"; grep -q "not supported" "$LOG.net" && ! grep -rq BAD src`}
	r.expect("first", 0, true, check...)
	r.expect("again", 0, false, check...)
	r.write("src/a.txt", "BAD\n")
	r.expect("fault", 1, true, check...)
}

func TestTheStartFolderAndTheLogAreKnown(t *testing.T) {
	r := newRepo(t)
	r.write("tool", "#!/bin/sh\necho run >>\"$LOG\"\nstat -L /dev/stdout\n")
	_ = os.Chmod(r.path("tool"), 0o755)
	ran := func() bool {
		before := r.runs()
		cmd := r.start([]string{"files", "--", "./tool"})
		out, err := os.Create(r.path("output.log"))
		if err != nil {
			t.Fatal(err)
		}
		defer out.Close()
		cmd.Stdout, cmd.Stderr = out, out
		if err := cmd.Run(); err != nil {
			t.Fatal(err)
		}
		return r.runs() > before
	}
	if !ran() || ran() {
		t.Fatal("want one run, then none")
	}
}

func TestAProcessLeftBehindLivesOn(t *testing.T) {
	r := newRepo(t)
	check := sh(`(sleep 5; echo late >"$LOG.late") >/dev/null 2>&1 & exit 3`)
	if code := r.once(check...); code != 3 {
		t.Fatalf("exit %d, want 3", code)
	}
	for range 200 {
		if _, err := os.Stat(r.log + ".late"); err == nil {
			return
		}
		time.Sleep(50 * time.Millisecond)
	}
	t.Fatal("it was stopped together with the tracer")
}

func TestInsideAnotherTracerItJustRuns(t *testing.T) {
	r := newRepo(t)
	outer := func() int {
		before := r.runs()
		cmd := r.command(tracer, append([]string{"-f", "-q", "-o", r.log + ".outer", binary, "files", "--env", "LOG", "--own", filepath.Dir(r.log), "--", "sh", "-c"}, `echo run >>"$LOG"; ! grep -rq BAD src`)...)
		if out, err := cmd.CombinedOutput(); err != nil {
			t.Fatalf("%v\n%s", err, out)
		}
		return r.runs() - before
	}
	for range 2 {
		if n := outer(); n != 1 {
			t.Fatalf("ran %d times, want once each time", n)
		}
	}
}

func TestCIAndOffAlwaysRun(t *testing.T) {
	r := newRepo(t)
	r.expect("first", 0, true, files...)
	r.env = []string{"CI=true"}
	r.expect("CI", 0, true, files...)
	r.env = []string{"ONCE=off"}
	r.expect("off", 0, true, files...)
	r.env = []string{"CI=false"}
	r.expect("CI=false", 0, false, files...)
	r.env = nil
	if r.once("clear") != 0 {
		t.Fatal("clear failed")
	}
	r.expect("after clear", 0, true, files...)
}

func TestAnOldOrDamagedPassIsForgotten(t *testing.T) {
	r := newRepo(t)
	passes := func() []string {
		all, _ := filepath.Glob(r.path(".git/once/*/*.json"))
		if len(all) != 1 {
			t.Fatalf("want one pass, got %v", all)
		}
		return all
	}
	r.expect("first", 0, true, files...)
	old := time.Now().Add(-15 * 24 * time.Hour)
	_ = os.Chtimes(passes()[0], old, old)
	r.expect("two weeks later", 0, true, files...)
	body, _ := os.ReadFile(passes()[0])
	_ = os.WriteFile(passes()[0], body[:len(body)/2], 0o644)
	r.expect("half written", 0, true, files...)
	r.expect("again", 0, false, files...)
}

func TestOutsideGitItJustRuns(t *testing.T) {
	r := newRepo(t)
	r.dir = t.TempDir()
	r.env = []string{"GIT_CEILING_DIRECTORIES=" + filepath.Dir(r.dir)}
	_ = os.Mkdir(r.path("src"), 0o755)
	r.expect("first", 0, true, files...)
	r.expect("second", 0, true, files...)
}

func TestWorktreesShareWhatPassed(t *testing.T) {
	r := newRepo(t)
	base := filepath.Dir(r.dir)
	check := sh(`! grep -rq BAD src && cat ../shared.txt`)
	_ = os.WriteFile(filepath.Join(base, "shared.txt"), []byte("1\n"), 0o644)
	r.expect("first", 0, true, check...)
	far := t.TempDir()
	near := filepath.Join(base, "near")
	r.git("worktree", "add", "-q", near)
	r.git("worktree", "add", "-q", filepath.Join(far, "far"))
	r.dir = near
	r.expect("same content in another worktree", 0, false, check...)
	r.dir = filepath.Join(far, "far")
	_ = os.WriteFile(filepath.Join(far, "shared.txt"), []byte("x\n"), 0o644)
	r.expect("a worktree with other neighbours", 0, true, check...)
	r.dir = near
	r.write("src/a.txt", "BAD\n")
	r.expect("fault in the other worktree", 1, true, sh(`! grep -rq BAD src`)...)
}

func TestExitCodesAndUsage(t *testing.T) {
	r := plainRepo(t)
	if got := r.once("files", "--", "sh", "-c", "exit 7"); got != 7 {
		t.Fatalf("exit %d, want 7", got)
	}
	if got := r.once("files", "--", "sh", "-c", "kill -9 $$"); got != 137 {
		t.Fatalf("exit %d, want 137", got)
	}
	for _, start := range [][]string{{"files"}, {"trace", "--out", filepath.Join(t.TempDir(), "t.json")}} {
		if got := r.once(append(start, "--", "no-such-program")...); got != 127 {
			t.Fatalf("%v: exit %d, want 127", start, got)
		}
	}
	for _, bad := range [][]string{{}, {"nope", "--", "true"}, {"files"}, {"files", "--"}, {"files", "--what", "x", "--", "true"},
		{"files", "--name", "--", "true"}, {"files", "--path", "x", "--", "true"}, {"commits", "--", "true"}, {"each", "--", "true", "x"}, {"each", "--", "{files}", "x"},
		{"inputs", "--name"}, {"inputs", "sh"}, {"trace", "--", "true"}, {"trace", "--out", "x"}} {
		if got := r.once(bad...); got != 2 {
			t.Fatalf("%v: exit %d, want 2", bad, got)
		}
	}
}

func TestAStopReachesTheCommand(t *testing.T) {
	r := newRepo(t)
	cmd := r.start(sh(`trap 'echo stopped >>"$LOG"; exit 3' TERM; while :; do sleep 0.05; done`))
	if err := cmd.Start(); err != nil {
		t.Fatal(err)
	}
	for r.runs() == 0 {
		time.Sleep(20 * time.Millisecond)
	}
	time.Sleep(100 * time.Millisecond)
	_ = cmd.Process.Signal(syscall.SIGTERM)
	_ = cmd.Wait()
	body, _ := os.ReadFile(r.log)
	if cmd.ProcessState.ExitCode() != 3 || !strings.Contains(string(body), "stopped") {
		t.Fatalf("exit %d, log %q", cmd.ProcessState.ExitCode(), body)
	}
}

// The scanner fails when any commit in its range adds the word BAD, like a secret scan.
const scan = `echo run >>"$LOG"; cat .scan-config 2>/dev/null; git log -p -U0 {range} >"$LOG.out" || exit 9; ! grep -q '^+BAD' "$LOG.out"`

var commits = []string{"commits", "--env", "RULES", "--", "sh", "-c", scan}

func (r *repo) scanned() string {
	body, _ := os.ReadFile(r.log + ".out")
	return string(body)
}

func TestOnlyNewCommitsAreScanned(t *testing.T) {
	r := newRepo(t)
	r.expect("first", 0, true, commits...)
	if !strings.Contains(r.scanned(), "first") {
		t.Fatal("the first scan must cover all history")
	}
	r.expect("again", 0, false, commits...)
	r.write("src/a.txt", "two\n")
	r.commit("second")
	r.expect("new commit", 0, true, commits...)
	if s := r.scanned(); !strings.Contains(s, "second") || strings.Contains(s, "first") {
		t.Fatalf("want only the new commit, got:\n%s", s)
	}
	r.expect("again", 0, false, commits...)
	r.env = []string{"CI=true"}
	r.expect("CI", 0, true, commits...)
	if !strings.Contains(r.scanned(), "first") {
		t.Fatal("CI must cover all history")
	}
}

// A secret that reaches history by any road is found, and stays red.
func TestASecretInHistoryIsFound(t *testing.T) {
	leak := func(r *repo) { r.write("src/a.txt", "BAD\n"); r.commit("leak") }
	for name, plant := range map[string]func(*repo){
		"new commit": leak,
		"removed again by the next commit": func(r *repo) {
			leak(r)
			r.write("src/a.txt", "good\n")
			r.commit("remove the leak")
		},
		"another branch": func(r *repo) {
			r.git("checkout", "-q", "-b", "side")
			leak(r)
			r.git("checkout", "-q", "main")
		},
		"a fetched branch": func(r *repo) {
			other := filepath.Join(r.t.TempDir(), "other")
			r.git("clone", "-q", "file://"+r.dir, other)
			o := &repo{t: r.t, dir: other, log: r.log}
			o.git("checkout", "-q", "-b", "theirs")
			leak(o)
			r.git("fetch", "-q", other, "theirs:refs/remotes/other/theirs")
		},
		"an amended commit": func(r *repo) {
			r.write("src/a.txt", "BAD\n")
			r.git("add", "-A")
			r.git("commit", "-q", "--amend", "-m", "first again")
		},
		"a rebased commit": func(r *repo) {
			r.git("checkout", "-q", "--orphan", "fresh")
			leak(r)
			r.git("branch", "-q", "-M", "fresh", "main")
		},
		"a tag": func(r *repo) {
			r.git("checkout", "-q", "--detach")
			leak(r)
			r.git("tag", "v1")
			r.git("checkout", "-q", "main")
		},
		"a detached head": func(r *repo) { r.git("checkout", "-q", "--detach"); leak(r) },
	} {
		t.Run(name, func(t *testing.T) {
			t.Parallel()
			r := newRepo(t)
			r.expect("clean", 0, true, commits...)
			plant(r)
			r.expect(name, 1, true, commits...)
			r.expect("still red", 1, true, commits...)
		})
	}
}

func TestANewRuleScansEverythingAgain(t *testing.T) {
	for name, change := range map[string]func(*repo){
		"rule file":   func(r *repo) { r.write(".scan-config", "strict\n") },
		"environment": func(r *repo) { r.env = []string{"RULES=strict"} },
	} {
		r := newRepo(t)
		r.expect("clean", 0, true, commits...)
		r.write("src/a.txt", "two\n")
		r.commit("second")
		r.expect("second", 0, true, commits...)
		change(r)
		r.expect(name, 0, true, commits...)
		if !strings.Contains(r.scanned(), "first") {
			t.Fatalf("%s: all history must be scanned again", name)
		}
	}
	// Another scanner, or another version of it, is another program or command line.
	r := newRepo(t)
	r.expect("clean", 0, true, commits...)
	other := append(append([]string{}, commits[:len(commits)-1]...), scan+" #2")
	r.expect("other scanner", 0, true, other...)
	if !strings.Contains(r.scanned(), "first") {
		t.Fatal("another scanner must scan all history")
	}
}

func TestDeepeningAShallowCloneScansTheOldCommits(t *testing.T) {
	r := newRepo(t)
	r.write("src/a.txt", "BAD\n")
	r.commit("old leak")
	r.write("src/a.txt", "good\n")
	r.commit("clean tip")
	clone := filepath.Join(t.TempDir(), "clone")
	r.git("clone", "-q", "--depth", "1", "file://"+r.dir, clone)
	r.dir = clone
	r.expect("shallow", 0, true, commits...)
	r.expect("again", 0, false, commits...)
	r.git("fetch", "-q", "--unshallow")
	r.expect("deepened", 1, true, commits...)
}

// Each file is judged by itself: the check fails when one of its arguments holds the word BAD. Like
// a formatter it looks for a config next to every file.
const each = `for f in "$@"; do echo "$f" >>"$LOG"; cat config.txt "$(dirname "$f")/.rc" 2>/dev/null; done; ! grep -q BAD "$@"`

func eachOf(files ...string) []string {
	return append([]string{"each", "--path", "shared.txt", "--path", "rules", "--", "sh", "-c", each, "sh", "{files}"}, files...)
}

func (r *repo) expectFiles(what string, code int, want []string, args ...string) {
	r.t.Helper()
	_ = os.Remove(r.log)
	if got := r.once(args...); got != code {
		r.t.Fatalf("%s: exit %d, want %d", what, got, code)
	}
	body, _ := os.ReadFile(r.log)
	if got := strings.Fields(string(body)); strings.Join(got, " ") != strings.Join(want, " ") {
		r.t.Fatalf("%s: checked %v, want %v", what, got, want)
	}
}

func TestEachChecksOnlyFilesThatHaveNotPassed(t *testing.T) {
	r := newRepo(t)
	all := []string{"src/a.txt", "src/b.txt"}
	r.expectFiles("first", 0, all, eachOf(all...)...)
	r.expectFiles("again", 0, nil, eachOf(all...)...)
	r.expectFiles("a subset", 0, nil, eachOf("src/b.txt")...)
	r.expectFiles("a file never checked", 0, []string{"docs/c.txt"}, eachOf("src/a.txt", "docs/c.txt")...)
	r.expectFiles("all three", 0, nil, eachOf("src/a.txt", "docs/c.txt", "src/b.txt")...)
	r.write("src/a.txt", "other\n")
	r.expectFiles("one edit", 0, []string{"src/a.txt"}, eachOf(all...)...)
	r.write("src/a.txt", "good\n")
	r.expectFiles("changed back", 0, nil, eachOf(all...)...)
	_ = os.Chmod(r.path("src/a.txt"), 0o755)
	r.expectFiles("executable bit", 0, []string{"src/a.txt"}, eachOf(all...)...)
	r.env = []string{"CI=true"}
	r.expectFiles("CI", 0, all, eachOf(all...)...)
}

func TestEachKeepsAFaultRed(t *testing.T) {
	r := newRepo(t)
	all := []string{"src/a.txt", "src/b.txt"}
	r.expectFiles("first", 0, all, eachOf(all...)...)
	r.write("src/b.txt", "BAD\n")
	for range 2 {
		r.expectFiles("planted fault", 1, []string{"src/b.txt"}, eachOf(all...)...)
	}
}

func TestEachStartsOverWhenAConfigChanges(t *testing.T) {
	all := []string{"src/a.txt", "docs/c.txt"}
	for _, config := range []string{"config.txt", "src/.rc", "docs/.rc", "shared.txt", "rules/deep/one.txt"} {
		r := newRepo(t)
		r.expectFiles("first", 0, all[:1], eachOf(all[0])...)
		r.expectFiles("the other one", 0, all[1:], eachOf(all...)...)
		r.expectFiles("again", 0, nil, eachOf(all...)...)
		r.write(config, "strict\n")
		r.expectFiles("new "+config, 0, all, eachOf(all...)...)
		r.expectFiles("again", 0, nil, eachOf(all...)...)
		r.write(config, "stricter\n")
		r.expectFiles("changed "+config, 0, all, eachOf(all...)...)
	}
}

// A judged file that another program reads on the side decides about more than itself.
func TestEachSeesAJudgedFileUsedAsConfig(t *testing.T) {
	r := newRepo(t)
	script := `for f in "$@"; do echo "$f" >>"$LOG"; done; for f in "$@"; do sh -c 'cat <src/b.txt' >/dev/null; done; true`
	args := func(files ...string) []string {
		return append([]string{"each", "--", "bash", "-c", script, "sh", "{files}"}, files...)
	}
	all := []string{"src/a.txt", "src/b.txt"}
	r.expectFiles("first", 0, all, args(all...)...)
	r.expectFiles("again", 0, nil, args(all...)...)
	r.write("src/b.txt", "new\n")
	r.expectFiles("the shared one changed", 0, all, args(all...)...)
}

// One program looks for the same name next to every file and above, as formatters do for their
// config. When that name is on the list of files itself, it still decides about the others.
func TestEachSeesAConfigNameAmongTheFiles(t *testing.T) {
	script := `for f in "$@"; do echo "$f" >>"$LOG"; read -r x <"$f"; d="$f"
while [ "$d" != . ]; do case "$d" in */*) d="${d%/*}" ;; *) d=. ;; esac; { read -r x <"$d/package.json"; } 2>/dev/null; done; done; true`
	for _, config := range []string{"package.json", "src/package.json"} {
		r := newRepo(t)
		all := []string{"docs/c.txt", config, "src/a.txt", "src/b.txt"}
		args := append([]string{"each", "--", "bash", "-c", script, "bash", "{files}"}, all...)
		r.write(config, "{}\n")
		r.expectFiles("first", 0, all, args...)
		r.write(config, "{\"strict\": true}\n")
		r.expectFiles("changed "+config, 0, all, args...)
		r.write("src/a.txt", "good too\n")
		r.expectFiles("an ordinary edit", 0, []string{"src/a.txt"}, args...)
		r.expectFiles("again", 0, nil, args...)
	}
}

func TestEachDoesNotRememberAFileItRewrote(t *testing.T) {
	r := newRepo(t)
	args := []string{"each", "--", "sh", "-c", `echo run >>"$LOG"; echo x >>src/a.txt`, "sh", "{files}", "src/a.txt"}
	r.expect("first", 0, true, args...)
	r.expect("second", 0, true, args...)
}
