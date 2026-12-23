package main

import (
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
)

// repo is a real git repository plus a log, outside it, of every time the check really ran.
type repo struct {
	t   *testing.T
	dir string
	log string
	env []string
}

var binary string

func TestMain(m *testing.M) {
	dir, err := os.MkdirTemp("", "once")
	if err != nil {
		panic(err)
	}
	binary = filepath.Join(dir, "once")
	if out, err := exec.Command("go", "build", "-o", binary, ".").CombinedOutput(); err != nil {
		panic(string(out))
	}
	code := m.Run()
	_ = os.RemoveAll(dir)
	os.Exit(code)
}

func newRepo(t *testing.T) *repo {
	t.Helper()
	r := &repo{t: t, dir: t.TempDir(), log: filepath.Join(t.TempDir(), "runs")}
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
		if !strings.HasPrefix(kv, "CI=") && !strings.HasPrefix(kv, "ONCE=") && !strings.HasPrefix(kv, "GIT_") {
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

func (r *repo) write(path, body string) {
	r.t.Helper()
	full := filepath.Join(r.dir, path)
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

func (r *repo) once(args ...string) int {
	r.t.Helper()
	cmd := r.command(binary, args...)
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

// The check fails when any file under src holds the word BAD.
const check = `echo run >>"$LOG"; ! grep -rq BAD src`

func files(extra ...string) []string {
	return append(append([]string{"files", "--path", "src"}, extra...), "--", "sh", "-c", check)
}

func TestPassIsRememberedAndAFaultIsStillCaught(t *testing.T) {
	r := newRepo(t)
	r.expect("first", 0, true, files()...)
	r.expect("again", 0, false, files()...)
	r.write("src/a.txt", "BAD\n")
	r.expect("planted fault", 1, true, files()...)
	r.expect("planted fault again", 1, true, files()...)
	r.commit("fault committed")
	r.expect("committed fault", 1, true, files()...)
	r.write("src/a.txt", "good\n")
	r.expect("changed back", 0, false, files()...)
	r.commit("fixed")
	r.expect("commit of known content", 0, false, files()...)
}

func TestOnlyDeclaredPathsCount(t *testing.T) {
	r := newRepo(t)
	r.expect("first", 0, true, files()...)
	r.write("docs/c.txt", "other\n")
	r.expect("edit outside", 0, false, files()...)
	whole := []string{"files", "--", "sh", "-c", check}
	r.expect("whole repository", 0, true, whole...)
	r.write("docs/c.txt", "third\n")
	r.expect("whole repository after an edit", 0, true, whole...)
}

func TestEveryKindOfChangeRunsAgain(t *testing.T) {
	cases := map[string]func(*repo){
		"edit":            func(r *repo) { r.write("src/a.txt", "new\n") },
		"staged edit":     func(r *repo) { r.write("src/a.txt", "new\n"); r.git("add", "-A") },
		"untracked file":  func(r *repo) { r.write("src/new.txt", "x\n") },
		"deleted file":    func(r *repo) { _ = os.Remove(filepath.Join(r.dir, "src/a.txt")) },
		"renamed file":    func(r *repo) { r.git("mv", "src/a.txt", "src/z.txt") },
		"executable bit":  func(r *repo) { _ = os.Chmod(filepath.Join(r.dir, "src/a.txt"), 0o755) },
		"file to symlink": func(r *repo) { p := filepath.Join(r.dir, "src/a.txt"); _ = os.Remove(p); _ = os.Symlink("b.txt", p) },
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
			r := newRepo(t)
			r.expect("first", 0, true, files()...)
			change(r)
			r.expect(name, 0, true, files()...)
			r.expect("again", 0, false, files()...)
		})
	}
}

func TestCommandEnvironmentAndExtraInputsCount(t *testing.T) {
	r := newRepo(t)
	r.write("ignored/lib.txt", "1\n")
	args := files("--env", "MODE", "--read", "ignored/lib.txt", "--stat", "ignored")
	r.expect("first", 0, true, args...)
	r.expect("again", 0, false, args...)
	r.env = []string{"MODE=x"}
	r.expect("environment", 0, true, args...)
	r.write("ignored/lib.txt", "2\n")
	r.expect("ignored file that is read", 0, true, args...)
	r.write("ignored/other.txt", "2\n")
	r.expect("folder identity", 0, true, args...)
	r.expect("other command", 0, true, "files", "--path", "src", "--", "sh", "-c", check+" ")
}

func TestARunThatChangesItsInputsIsNotRemembered(t *testing.T) {
	r := newRepo(t)
	args := []string{"files", "--path", "src", "--", "sh", "-c", `echo run >>"$LOG"; echo more >>src/a.txt`}
	r.expect("first", 0, true, args...)
	r.expect("second", 0, true, args...)
}

func TestCIAndOffAlwaysRun(t *testing.T) {
	r := newRepo(t)
	r.expect("first", 0, true, files()...)
	r.env = []string{"CI=true"}
	r.expect("CI", 0, true, files()...)
	r.env = []string{"ONCE=off"}
	r.expect("off", 0, true, files()...)
	r.env = []string{"CI=false"}
	r.expect("CI=false", 0, false, files()...)
	r.env = nil
	if r.once("clear") != 0 {
		t.Fatal("clear failed")
	}
	r.expect("after clear", 0, true, files()...)
}

func TestAnEmptyGlobIsNeverRemembered(t *testing.T) {
	r := newRepo(t)
	args := []string{"files", "--path", "nowhere", "--", "sh", "-c", check}
	r.expect("first", 0, true, args...)
	r.expect("second", 0, true, args...)
}

func TestOutsideGitItJustRuns(t *testing.T) {
	r := newRepo(t)
	r.dir = t.TempDir()
	r.env = []string{"GIT_CEILING_DIRECTORIES=" + filepath.Dir(r.dir)}
	_ = os.Mkdir(filepath.Join(r.dir, "src"), 0o755)
	r.expect("first", 0, true, files()...)
	r.expect("second", 0, true, files()...)
}

func TestWorktreesShareWhatPassed(t *testing.T) {
	r := newRepo(t)
	r.expect("first", 0, true, files()...)
	other := filepath.Join(t.TempDir(), "other")
	r.git("worktree", "add", "-q", other)
	r.dir = other
	r.expect("same content in another worktree", 0, false, files()...)
	r.write("src/a.txt", "BAD\n")
	r.expect("fault in the other worktree", 1, true, files()...)
}

func TestExitCodesAndUsage(t *testing.T) {
	r := newRepo(t)
	if got := r.once("files", "--", "sh", "-c", "exit 7"); got != 7 {
		t.Fatalf("exit %d, want 7", got)
	}
	for _, bad := range [][]string{{}, {"nope", "--", "true"}, {"files"}, {"files", "--"}, {"files", "--what", "x", "--", "true"},
		{"files", "--path", "--", "true"}, {"commits", "--", "true"}, {"each", "--", "true", "x"}, {"each", "--", "{files}", "x"}} {
		if got := r.once(bad...); got != 2 {
			t.Fatalf("%v: exit %d, want 2", bad, got)
		}
	}
}

// The scanner fails when any commit in its range adds the word BAD, like a secret scan.
const scan = `echo run >>"$LOG"; git log -p -U0 {range} >"$LOG.out" || exit 9; ! grep -q '^+BAD' "$LOG.out"`

var commits = []string{"commits", "--path", ".scan-config", "--", "sh", "-c", scan}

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
}

func TestASecretInHistoryStaysRed(t *testing.T) {
	r := newRepo(t)
	r.expect("clean", 0, true, commits...)
	r.write("src/a.txt", "BAD\n")
	r.commit("leak")
	r.write("src/a.txt", "good\n")
	r.commit("remove the leak")
	r.expect("leak below the tip", 1, true, commits...)
	r.expect("still red", 1, true, commits...)
	r.commit("more work")
	r.expect("red after more commits", 1, true, commits...)
}

func TestASecretOnAnotherBranchIsFound(t *testing.T) {
	r := newRepo(t)
	r.expect("clean", 0, true, commits...)
	r.git("checkout", "-q", "-b", "side")
	r.write("src/a.txt", "BAD\n")
	r.commit("leak")
	r.git("checkout", "-q", "main")
	r.expect("other branch", 1, true, commits...)
}

func TestAnAmendedCommitIsScanned(t *testing.T) {
	r := newRepo(t)
	r.expect("clean", 0, true, commits...)
	r.write("src/a.txt", "BAD\n")
	r.git("add", "-A")
	r.git("commit", "-q", "--amend", "-m", "first again")
	r.expect("amended", 1, true, commits...)
}

func TestAConfigChangeScansEverythingAgain(t *testing.T) {
	r := newRepo(t)
	r.expect("clean", 0, true, commits...)
	r.write(".scan-config", "strict\n")
	r.expect("new config", 0, true, commits...)
	if !strings.Contains(r.scanned(), "first") {
		t.Fatal("a config change must scan all history again")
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
	r.git("fetch", "-q", "--unshallow")
	r.expect("deepened", 1, true, commits...)
}

// Each file is judged by itself: the check fails when one of its arguments holds the word BAD.
const each = `for f in "$@"; do echo "$f" >>"$LOG"; done; ! grep -q BAD "$@"`

func eachOf(files ...string) []string {
	return append([]string{"each", "--path", "config.txt", "--", "sh", "-c", each, "sh", "{files}"}, files...)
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
	r.write("src/a.txt", "other\n")
	r.expectFiles("one edit", 0, []string{"src/a.txt"}, eachOf(all...)...)
	r.write("src/a.txt", "good\n")
	r.expectFiles("changed back", 0, nil, eachOf(all...)...)
	_ = os.Chmod(filepath.Join(r.dir, "src/a.txt"), 0o755)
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

func TestEachStartsOverWhenTheConfigChanges(t *testing.T) {
	r := newRepo(t)
	all := []string{"src/a.txt", "src/b.txt"}
	r.expectFiles("no config yet", 0, all, eachOf(all...)...)
	r.expectFiles("again", 0, nil, eachOf(all...)...)
	r.write("config.txt", "strict\n")
	r.expectFiles("new config", 0, all, eachOf(all...)...)
	r.expectFiles("again", 0, nil, eachOf(all...)...)
}

func TestEachDoesNotRememberAFileItRewrote(t *testing.T) {
	r := newRepo(t)
	args := []string{"each", "--", "sh", "-c", `echo run >>"$LOG"; echo x >>src/a.txt`, "sh", "{files}", "src/a.txt"}
	r.expect("first", 0, true, args...)
	r.expect("second", 0, true, args...)
}
