package main

import (
	"os"
	"path/filepath"
	"reflect"
	"slices"
	"strings"
	"testing"
)

// The log lines come from real runs of ratchet's probe matrix; each one was once read wrongly.

func looks(t *testing.T, lines ...string) (map[string][]string, []process) {
	t.Helper()
	out := map[string][]string{}
	r := newReader(func(e event) {
		if !slices.Contains(out[string(e.Kind)], e.Path) {
			out[string(e.Kind)] = append(out[string(e.Kind)], e.Path)
		}
	})
	r2 := strings.NewReader(`1 execve("/k/sh", ["sh"], 0x7ff /* 9 vars */) = 0` + "\n" + strings.Join(lines, "\n") + "\n")
	if err := r.read(r2); err != nil {
		t.Fatal(err)
	}
	return out, r.all
}

const at = "AT_FDCWD</box>"

func same(t *testing.T, got []string, want ...string) {
	t.Helper()
	if !reflect.DeepEqual(got, want) && len(got)+len(want) > 0 {
		t.Fatalf("got %q, want %q", got, want)
	}
}

func TestPaths(t *testing.T) {
	got, _ := looks(t,
		`1 openat(`+at+`, "a.sh", O_RDONLY) = 3</box/a.sh>`,
		`1 openat(`+at+`, "/box/b.sh", O_RDONLY) = 3</box/b.sh>`,
		`1 openat(`+at+`, "gone", O_RDONLY) = -1 ENOENT (No such file or directory)`,
		`1 openat(5</box/src>, "d.sh", O_RDONLY) = 6</box/src/d.sh>`,
		`1 getdents64(5</box/src>, 0x1 /* 3 entries */, 32768) = 80`,
		`1 openat(`+at+`, "\360\237\232\200.yaml", O_RDONLY) = 3</box/x>`,
		`1 newfstatat(4<socket:[21]>, "", {st_mode=S_IFSOCK|0777}, AT_EMPTY_PATH) = 0`,
		`1 newfstatat(5</box/e.sh>, "", {st_mode=S_IFREG|0644}, AT_EMPTY_PATH) = 0`,
		`1 openat(`+at+`, "/nix/store/a/bin/sh", O_RDONLY) = 3</nix/store/a/bin/sh>`,
		`1 openat(`+at+`, "/nix/store/../../box/seen.sh", O_RDONLY) = 3</box/seen.sh>`)
	same(t, got["look"], "/k/sh", "/box/a.sh", "/box/b.sh", "/box/src/d.sh", "/box/🚀.yaml", "/box/e.sh", "/nix/store/../../box/seen.sh")
	same(t, got["missing"], "/box/gone")
	same(t, got["list"], "/box/src")
	same(t, got["opaque"])
}

func TestAnswersAreNotPaths(t *testing.T) {
	got, _ := looks(t,
		`1 readlink("/box/link", "target.sh", 4096) = 9`,
		`1 readlinkat(`+at+`, "l2", "t2.sh", 4096) = 5`,
		`1 getxattr("/box/a.sh", "system.posix_acl_access", "\2\0", 132) = 2`,
		`1 symlink("text", "/box/new") = 0`,
		`1 getcwd("/box", 4096) = 5`)
	same(t, got["look"], "/k/sh", "/box/link", "/box/l2", "/box/a.sh")
	same(t, got["make"], "/box/new")
}

func TestAGrandchildBeforeItsParentReturns(t *testing.T) {
	got, all := looks(t,
		`1 clone(child_stack=NULL, flags=SIGCHLD <unfinished ...>`,
		`2 openat(`+at+`, "early.sh", O_RDONLY) = 3</x>`,
		`1 <... clone resumed>) = 2`,
		`2 openat(`+at+`, "late.sh", O_RDONLY) = 3</x>`,
		`2 +++ exited with 0 +++`)
	same(t, got["look"], "/k/sh", "/box/early.sh", "/box/late.sh")
	same(t, got["opaque"])
	if last := all[len(all)-1]; last.Parent != all[len(all)-2].ID {
		t.Fatalf("parents: %+v", all)
	}
}

func TestSplitAndCutCalls(t *testing.T) {
	got, _ := looks(t,
		`1 openat(`+at+`, "split.sh", O_RDONLY <unfinished ...>`, `1 <... openat resumed>) = 3</x>`,
		`1 ???(`,
		`1 openat(`+at+`, "cut.sh", O_RDONLY <unfinished ...>`, `1 +++ killed by SIGKILL +++`)
	same(t, got["look"], "/k/sh", "/box/split.sh", "/box/cut.sh")
	same(t, got["opaque"])
	got, _ = looks(t, `1 openat(`+at+`, "cut.sh", O_RDONLY <unfinished ...>`, `1 <... ??? resumed>) = ?`, `1 +++ killed by SIGKILL +++`)
	same(t, got["look"], "/k/sh", "/box/cut.sh")
	same(t, got["opaque"])
}

func TestAThreadThatStartsAProgram(t *testing.T) {
	for _, wording := range []string{"unfinished", "pid changed to 2"} {
		got, all := looks(t, `1 clone(flags=SIGCHLD) = 2`,
			`2 clone(child_stack=0x1, flags=CLONE_VM|CLONE_FS|CLONE_THREAD) = 3`,
			`3 openat(`+at+`, "t.sh", O_RDONLY) = 3</x>`,
			`3 execve("/usr/bin/docker", ["docker", "ps"], 0x1 /* 8 vars */ <`+wording+` ...>`,
			`2 +++ superseded by execve in pid 3 +++`,
			`2 <... execve resumed>) = -1 (errno 18446744073709551595)`,
			`2 openat(`+at+`, "after.sh", O_RDONLY) = 3</x>`)
		same(t, got["look"], "/k/sh", "/box/t.sh", "/usr/bin/docker", "/box/after.sh")
		same(t, got["opaque"])
		same(t, all[len(all)-1].Argv, "docker", "ps")
	}
	got, _ := looks(t, `1 clone(flags=SIGCHLD) = 2`, `2 +++ superseded by execve in pid 7 +++`)
	if len(got["opaque"]) != 1 {
		t.Fatal("a take-over that is not explained must be opaque")
	}
}

func TestThreadsShareAFolderProcessesDoNot(t *testing.T) {
	got, _ := looks(t, `1 clone(flags=CLONE_VM|CLONE_FS|CLONE_THREAD) = 3`, `3 chdir("/box/sub") = 0`, `1 access("thread.sh", R_OK) = 0`,
		`1 clone(flags=SIGCHLD) = 4`, `4 chdir("/box/other") = 0`, `1 access("mine.sh", R_OK) = 0`)
	same(t, got["look"], "/k/sh", "/box/sub", "/box/sub/thread.sh", "/box/other", "/box/sub/mine.sh")
}

func TestANumberUsedAgain(t *testing.T) {
	_, all := looks(t, `1 clone(flags=SIGCHLD) = 2`, `2 execve("/k/a", ["a"], 0x1) = 0`, `2 +++ exited with 0 +++`,
		`1 clone(flags=SIGCHLD) = 2`, `2 execve("/k/b", ["b"], 0x1) = 0`)
	if b := all[len(all)-1]; b.Argv[0] != "b" || all[b.Parent-1].Argv[0] != "sh" {
		t.Fatalf("%+v", all)
	}
}

func TestOpaque(t *testing.T) {
	for reason, line := range map[string]string{
		"network":          `1 connect(3<TCP:[1]>, {sa_family=AF_INET, sin_port=htons(443), sin_addr=inet_addr("1.1.1.1")}, 16) = 0`,
		"used the network": `1 sendto(3<UDP:[1]>, "x", 1, 0, {sa_family=AF_INET6, sin6_port=htons(53)}, 28) = 1`,
		"network server":   `1 listen(3<TCP:[127.0.0.1:80]>, 5) = 0`,
		"io_uring":         `1 io_uring_setup(64, {}) = 5<anon_inode:[io_uring]>`,
		"ptrace":           `1 ptrace(PTRACE_TRACEME) = 0`,
		"unshare":          `1 unshare(CLONE_NEWNS) = 0`,
		"namespace":        `1 clone(flags=CLONE_NEWUSER|SIGCHLD) = 9`,
		"cut a long":       `1 openat(` + at + `, "aaa"..., O_RDONLY) = 3</x>`,
		"could not be":     `1 openat(7, "x", O_RDONLY) = 3</x>`,
		"unreadable call":  `1 what is this`,
		"lost the start":   `1 <... openat resumed>) = 3</x>`,
		"no known parent":  `9 openat(` + at + `, "x", O_RDONLY) = 3</x>`,
		"unreadable trace": `garbage`,
		"could not name":   `1 getdents64(5, 0x1, 32768) = 80`,
	} {
		got, _ := looks(t, line)
		if !strings.Contains(strings.Join(got["opaque"], "|"), reason) {
			t.Errorf("%s: want %q, got %q", line, reason, got["opaque"])
		}
	}
	got, _ := looks(t, `1 connect(3<UNIX-STREAM:[1]>, {sa_family=AF_UNIX, sun_path="/var/run/docker.sock"}, 23) = 0`,
		`1 connect(3<UNIX-STREAM:[1]>, {sa_family=AF_UNIX, sun_path="/run/gone"}, 23) = -1 ENOENT (No such file or directory)`)
	same(t, got["service"], "/var/run/docker.sock")
	same(t, got["missing"], "/run/gone")
}

func TestUnescape(t *testing.T) {
	if got := unescape(`a\"b\303\251\n`); got != "a\"bé\n" {
		t.Fatalf("%q", got)
	}
}

func TestTheTraceCommand(t *testing.T) {
	r := newRepo(t)
	out := filepath.Join(t.TempDir(), "t.json")
	if code := r.once("trace", "--out", out, "--", "sh", "-c", "cat src/a.txt; exit 4"); code != 4 {
		t.Fatalf("exit %d", code)
	}
	body, err := os.ReadFile(out)
	if err != nil || !strings.Contains(string(body), r.path("src/a.txt")) || !strings.Contains(string(body), `"argv":["cat","src/a.txt"]`) {
		t.Fatalf("%v\n%s", err, body)
	}
}

func TestTheInputsCommand(t *testing.T) {
	r := newRepo(t)
	r.expect("first", 0, true, files...)
	out, err := r.command(binary, "inputs", "--name", "sh").Output()
	if err != nil || !strings.Contains(string(out), `["src/","folder `) || !strings.Contains(string(out), `["src/a.txt","100644 blob `) {
		t.Fatalf("%v\n%s", err, out)
	}
}
