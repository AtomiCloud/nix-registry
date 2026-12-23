package main

import (
	"bufio"
	"fmt"
	"io"
	"path"
	"strings"
)

// The trace reader turns an strace log into what each process looked at. What it cannot follow
// exactly becomes an "opaque" event: the run is then never remembered. The rules and test cases are
// shared with ratchet's check reuse.

// straceArgs: -D keeps the command our own child, with its own exit code and signals, and lets a
// process it leaves behind live on under the tracer: let go of, its file calls would fail. %file covers every call that takes a path, a failed one included.
var straceArgs = []string{
	"-D", "-f", "--seccomp-bpf", "-q", "-y", "-s", "65536", "-e", "signal=none", "-e",
	"trace=%file,getdents,getdents64,chdir,fchdir,connect,listen,sendto,sendmsg,sendmmsg,clone,clone3,fork,vfork,io_uring_setup,open_by_handle_at,ptrace,unshare,setns",
}

type kind string

const (
	look    kind = "look"    // was there
	missing kind = "missing" // was not there
	list    kind = "list"    // folder whose entries were read
	create  kind = "make"    // made by this process, or emptied before it was read
	ensure  kind = "open-or-make"
	remove  kind = "remove"
	service kind = "service" // talked to a local socket
	opaque  kind = "opaque"  // something the trace cannot follow; path holds the reason
)

type event struct {
	Proc int    `json:"proc"`
	Kind kind   `json:"kind"`
	Path string `json:"path"`
}

// process is one program run: an execve starts a new argv in the same process.
type process struct {
	ID     int      `json:"id"`
	Parent int      `json:"parent"`
	Dir    string   `json:"dir"`
	Argv   []string `json:"argv"`
}

type folder struct{ cwd string }

type tracee struct {
	id       int
	known    bool // its parent is known
	fs       *folder
	buffered []string
	pending  string
	hasPend  bool
	exited   bool
	replaced bool
}

type reader struct {
	root   string // the pid strace started
	cwd    string // where it started
	starts int    // programs the first process became: once itself, then the command
	ended  bool   // that process has ended
	procs  map[string]*tracee
	all    []process
	emit   func(event)
	broken string
}

func newReader(emit func(event)) *reader {
	return &reader{procs: map[string]*tracee{}, emit: emit}
}

// over reports whether the command and everything it started have ended.
func (r *reader) over() bool {
	if !r.ended {
		return false
	}
	for _, p := range r.procs {
		if !p.exited {
			return false
		}
	}
	return true
}

func (r *reader) read(in io.Reader) error {
	buf := bufio.NewReaderSize(in, 1<<20)
	for {
		text, err := buf.ReadString('\n')
		text = strings.TrimSuffix(text, "\n")
		if text != "" {
			r.line(text)
		}
		if err == io.EOF {
			break
		}
		if err != nil {
			return err
		}
	}
	for _, p := range r.procs {
		if p.known {
			r.cut(p)
		} else if len(p.buffered) > 0 {
			r.fail("a process has no known parent")
		}
	}
	if r.broken != "" {
		r.emit(event{Kind: opaque, Path: r.broken})
	}
	return nil
}

func (r *reader) fail(format string, args ...any) {
	if r.broken == "" {
		r.broken = fmt.Sprintf(format, args...)
	}
}

// storeOnly is a finished call that only looks into /nix/store: two thirds of a log, and never an
// input, because a store path names its content.
func storeOnly(text string) bool {
	const store = `"/nix/store/`
	open := strings.IndexByte(text, '(')
	if open < 0 {
		return false
	}
	rest := text[open+1:]
	switch text[:open] {
	case "openat", "newfstatat", "statx", "readlinkat", "faccessat", "faccessat2":
		at := strings.Index(rest, ">, ")
		if !strings.HasPrefix(rest, "AT_FDCWD<") || at < 0 {
			return false
		}
		rest = rest[at+3:]
	case "readlink", "access", "stat", "lstat", "open":
	default:
		return false
	}
	return strings.HasPrefix(rest, store) && !strings.Contains(rest, "O_CREAT") &&
		!strings.Contains(rest, "/..") && !strings.HasSuffix(rest, " ...>")
}

func (r *reader) line(raw string) {
	pid, text, ok := strings.Cut(raw, " ")
	text = strings.TrimLeft(text, " ")
	if !ok || !digits(pid) {
		r.fail("unreadable trace line: %.120s", raw)
		return
	}
	p := r.procs[pid]
	if p == nil {
		// The first process is the command; any other can appear before its parent's fork returned.
		p = &tracee{fs: &folder{}}
		if r.root == "" {
			r.root, p.known = pid, true
			p.fs.cwd = r.cwd
			p.id = r.start(0, r.cwd, nil)
		}
		r.procs[pid] = p
	}
	if storeOnly(text) && !p.exited {
		return
	}
	r.event(pid, p, text)
}

func digits(s string) bool {
	for _, c := range s {
		if c < '0' || c > '9' {
			return false
		}
	}
	return s != ""
}

func (r *reader) start(parent int, dir string, argv []string) int {
	r.all = append(r.all, process{ID: len(r.all) + 1, Parent: parent, Dir: dir, Argv: argv})
	return len(r.all)
}

func (r *reader) event(pid string, p *tracee, text string) {
	if by, ok := strings.CutPrefix(text, "+++ superseded by execve in pid "); ok {
		r.supersede(pid, strings.TrimSuffix(by, " +++"))
		return
	}
	if strings.HasPrefix(text, "+++") {
		if pid == r.root {
			r.ended = true
		}
		// Killed inside a call: it still looked at that path.
		if p.known {
			r.cut(p)
			delete(r.procs, pid)
		} else {
			p.buffered, p.exited = append(p.buffered, "+++"), true
		}
		return
	}
	// "???(" is a process killed before the call began.
	if strings.HasPrefix(text, "???(") || strings.HasPrefix(text, "---") {
		return
	}
	if p.exited {
		r.fail("process number %s was used twice before its parent was known", pid)
		return
	}
	if head, ok := unfinished(text); ok {
		p.pending, p.hasPend = head, true
		return
	}
	if rest, ok := strings.CutPrefix(text, "<... "); ok {
		name, tail, ok := strings.Cut(rest, " resumed>")
		if !ok {
			r.fail("unreadable trace line: %.120s", text)
			return
		}
		// The program did start (supersede); strace prints a made-up result here.
		if p.replaced && strings.HasPrefix(name, "execve") {
			p.replaced = false
			return
		}
		// Killed inside the call: strace no longer knows which one it was, but we do.
		if name == "???" && p.hasPend {
			name, _, _ = strings.Cut(p.pending, "(")
			tail = ") = ? "
		}
		head, had := p.pending, p.hasPend
		p.pending, p.hasPend = "", false
		if !had || !strings.HasPrefix(head, name+"(") {
			r.fault(p, "lost the start of a "+name+" call")
			return
		}
		text = head + tail
	}
	if p.known {
		r.call(p, text)
	} else {
		// Its own forks are replayed with the rest once its parent is known.
		p.buffered = append(p.buffered, text)
	}
}

func unfinished(text string) (string, bool) {
	if head, ok := strings.CutSuffix(text, "<unfinished ...>"); ok {
		return strings.TrimRight(head, " "), true
	}
	if at := strings.LastIndex(text, "<pid changed to "); at >= 0 {
		if n, ok := strings.CutSuffix(text[at+len("<pid changed to "):], " ...>"); ok && digits(n) {
			return strings.TrimRight(text[:at], " "), true
		}
	}
	return "", false
}

// supersede: a thread that starts a program takes over the number of its leader.
func (r *reader) supersede(leader, thread string) {
	p := r.procs[thread]
	if p == nil || !p.hasPend || !strings.HasPrefix(p.pending, "execve") {
		r.fail("process %s took over %s in a way the trace does not show", thread, leader)
		return
	}
	text := p.pending + ") = 0"
	p.pending, p.hasPend, p.replaced = "", false, true
	delete(r.procs, thread)
	r.procs[leader] = p
	if p.known {
		r.call(p, text)
	} else {
		p.buffered = append(p.buffered, text)
	}
}

func (r *reader) cut(p *tracee) {
	if p.hasPend {
		head := p.pending
		p.pending, p.hasPend = "", false
		r.call(p, head+") = ? ")
	}
}

func (r *reader) fault(p *tracee, reason string) {
	if p.known {
		r.emit(event{p.id, opaque, reason})
	} else {
		p.buffered = append(p.buffered, "!"+reason)
	}
}

func (r *reader) child(pid string, parent *tracee, thread bool) {
	was := r.procs[pid]
	next := &tracee{known: true, fs: parent.fs, id: parent.id}
	if !thread {
		next.fs = &folder{parent.fs.cwd}
		next.id = r.start(parent.id, parent.fs.cwd, r.all[parent.id-1].Argv)
	}
	// A number may come back after its process ended: the newest fork owns it.
	r.procs[pid] = next
	if was == nil || was.known {
		return
	}
	next.pending, next.hasPend, next.replaced = was.pending, was.hasPend, was.replaced
	for _, text := range was.buffered {
		r.call(next, text)
	}
	if was.exited {
		delete(r.procs, pid)
	}
}

var forks = map[string]bool{"clone": true, "clone3": true, "fork": true, "vfork": true}

// hides are calls after which files can be read without the trace showing it.
var hides = map[string]bool{"io_uring_setup": true, "open_by_handle_at": true, "ptrace": true, "setns": true, "unshare": true}

func (r *reader) call(p *tracee, text string) {
	if text == "+++" {
		r.cut(p)
		return
	}
	if reason, ok := strings.CutPrefix(text, "!"); ok {
		r.fault(p, reason)
		return
	}
	name, body, found := strings.Cut(text, "(")
	if !found || !word(name) {
		r.fault(p, fmt.Sprintf("unreadable call: %.80s", text))
		return
	}
	args, result := splitArgs(body)
	ok := result != "" && result[0] >= '0' && result[0] <= '9'
	if forks[name] {
		if strings.Contains(body, "CLONE_NEW") {
			r.fault(p, "started a process in a namespace of its own")
		}
		if value, _, _ := strings.Cut(result, "<"); ok && value != "0" {
			r.child(strings.TrimSpace(strings.Fields(value)[0]), p, strings.Contains(body, "CLONE_FS"))
		}
		return
	}
	for _, a := range args {
		if strings.HasPrefix(a, "AT_FDCWD<") {
			if cwd, ok := handlePath(a); ok {
				p.fs.cwd = cwd
			}
			break
		}
	}
	say := func(k kind, path string) { r.emit(event{p.id, k, path}) }
	switch {
	case name == "getcwd":
		return
	case hides[name]:
		if ok {
			say(opaque, "used "+name+", which hides file reads")
		}
		return
	case name == "connect", name == "sendto", name == "sendmsg", name == "sendmmsg":
		r.talk(p, name, body, ok)
		return
	case name == "listen":
		if ok && !strings.Contains(first(args), "UNIX") {
			say(opaque, "opened a network server")
		}
		return
	case name == "fchdir":
		if ok {
			if to, found := handlePath(first(args)); found {
				p.fs.cwd = to
			} else {
				p.fs.cwd = ""
			}
		}
		return
	case name == "getdents" || name == "getdents64":
		if dir, found := handlePath(first(args)); found {
			say(list, dir)
		} else {
			say(opaque, "listed a folder the trace could not name")
		}
		return
	}
	if strings.Contains(body, `"...`) {
		say(opaque, "the trace cut a long argument of "+name)
		return
	}
	paths, placed := pathArgs(name, args, p.fs.cwd)
	if !placed {
		say(opaque, "a relative path in "+name+" could not be placed")
		return
	}
	if len(paths) == 0 {
		return
	}
	state := look
	if !ok && (strings.Contains(result, " ENOENT ") || strings.Contains(result, " ENOTDIR ")) {
		state = missing
	}
	last := len(paths) - 1
	switch name {
	case "execve", "execveat":
		say(state, paths[0])
		if ok {
			if p == r.procs[r.root] {
				r.starts++
			}
			p.id = r.start(p.id, p.fs.cwd, argvOf(args, name))
		}
	case "chdir":
		say(state, paths[0])
		if ok {
			p.fs.cwd = paths[0]
		}
	case "open", "openat", "openat2", "creat":
		if ok && (name == "creat" || strings.Contains(body, "O_CREAT")) {
			if name == "creat" || strings.Contains(body, "O_TRUNC") || strings.Contains(body, "O_EXCL") {
				say(create, paths[0])
			} else {
				say(ensure, paths[0])
			}
			return
		}
		say(state, paths[0])
	case "mkdir", "mkdirat", "mknod", "mknodat", "symlink", "symlinkat":
		if ok {
			say(create, paths[last])
		} else {
			say(state, paths[last])
		}
	case "rename", "renameat", "renameat2", "link", "linkat":
		if !ok {
			// Which of the two was missing is not in the result.
			say(opaque, "a failed "+name)
			return
		}
		say(look, paths[0])
		if strings.HasPrefix(name, "rename") {
			say(remove, paths[0])
		}
		if strings.Contains(body, "RENAME_EXCHANGE") {
			say(opaque, "swapped two files")
		}
		say(create, paths[last])
	case "unlink", "unlinkat", "rmdir":
		say(state, paths[0])
		if ok {
			say(remove, paths[0])
		}
	default:
		if state == missing && len(paths) > 1 {
			say(opaque, "a failed "+name)
			return
		}
		for _, path := range paths {
			say(state, path)
		}
	}
}

// talk: a network peer or a service can answer differently next time.
func (r *reader) talk(p *tracee, name, body string, ok bool) {
	if strings.Contains(body, "sa_family=AF_INET") {
		r.fault(p, "used the network")
		return
	}
	if !strings.Contains(body, "sa_family=AF_UNIX") {
		if name == "connect" && !strings.Contains(body, "AF_NETLINK") && !strings.Contains(body, "AF_UNSPEC") {
			r.fault(p, "connected to something the trace could not name")
		}
		return
	}
	_, rest, found := strings.Cut(body, `sun_path="`)
	at := strings.IndexByte(rest, '"')
	if !found || at < 0 {
		r.fault(p, "talked to a service without a path")
		return
	}
	socket := unescape(rest[:at])
	switch {
	case !path.IsAbs(socket):
		r.fault(p, "talked to a service ("+socket+")")
	case ok:
		r.emit(event{p.id, service, path.Clean(socket)})
	default:
		r.emit(event{p.id, missing, path.Clean(socket)})
	}
}

func word(s string) bool {
	for _, c := range s {
		if (c < 'a' || c > 'z') && (c < '0' || c > '9') && c != '_' {
			return false
		}
	}
	return s != ""
}

func first(args []string) string {
	if len(args) == 0 {
		return ""
	}
	return args[0]
}

// splitArgs cuts the arguments at the top level: strings, <handle paths>, (), [] and {} stay whole.
// The result is what follows "= ".
func splitArgs(body string) (args []string, result string) {
	depth, start := 0, 0
	quoted, angle := false, false
	for i := 0; i < len(body); i++ {
		c := body[i]
		switch {
		case quoted:
			if c == '\\' {
				i++
			} else if c == '"' {
				quoted = false
			}
		case angle:
			if c == '\\' {
				i++
			} else if c == '>' && !(i > 0 && body[i-1] == '-') { // "<TCP:[a->b]>"
				angle = false
			}
		case c == '"':
			quoted = true
		case c == '<' && i > 0 && (body[i-1] >= '0' && body[i-1] <= '9' || body[i-1] >= 'A' && body[i-1] <= 'Z'):
			angle = true
		case c == '(' || c == '[' || c == '{':
			depth++
		case c == ')' || c == ']' || c == '}':
			if depth == 0 {
				args = append(args, strings.TrimSpace(body[start:i]))
				_, result, _ = strings.Cut(body[i:], "= ")
				return args, result
			}
			depth--
		case c == ',' && depth == 0:
			args = append(args, strings.TrimSpace(body[start:i]))
			start = i + 1
		}
	}
	return append(args, strings.TrimSpace(body[start:])), ""
}

func literal(arg string) (string, bool) {
	if len(arg) < 2 || arg[0] != '"' || arg[len(arg)-1] != '"' {
		return "", false
	}
	return unescape(arg[1 : len(arg)-1]), true
}

// handlePath is the folder or file behind a handle: 3</a/b> or AT_FDCWD</a/b>.
func handlePath(arg string) (string, bool) {
	at := strings.IndexByte(arg, '<')
	if at < 0 || (arg[:at] != "AT_FDCWD" && !digits(arg[:at])) {
		return "", false
	}
	end := strings.LastIndexByte(arg, '>')
	if end <= at+1 || arg[at+1] != '/' {
		return "", false
	}
	return strings.Clone(unescape(arg[at+1 : end])), true
}

// pathArgs are the arguments that name files. Order and count follow the call.
func pathArgs(name string, args []string, cwd string) ([]string, bool) {
	// Where a call answers with text (a link's target, an attribute), only its first string is a path.
	one := strings.HasPrefix(name, "readlink") || strings.Contains(name, "xattr") || strings.HasPrefix(name, "execve")
	// The first string of a symlink call is the link's text.
	skip := strings.HasPrefix(name, "symlink")
	var out []string
	strs := 0
	for i, arg := range args {
		value, ok := literal(arg)
		if !ok {
			continue
		}
		strs++
		if skip && strs == 1 {
			continue
		}
		if one && strs > 1 {
			break
		}
		base, based := "", false
		if i > 0 {
			base, based = handlePath(args[i-1])
		}
		switch {
		case value == "":
			// "" asks about the handle itself; a handle on a socket or a pipe has no path.
			if based {
				out = append(out, base)
			}
		case value[0] == '/':
			out = append(out, strings.Clone(value))
		case based:
			out = append(out, base+"/"+value)
		case i > 0 && digits(args[i-1]) || cwd == "":
			return nil, false
		default:
			out = append(out, cwd+"/"+value)
		}
	}
	return out, true
}

func argvOf(args []string, name string) []string {
	at := 1
	if name == "execveat" {
		at = 2
	}
	if len(args) <= at || !strings.HasPrefix(args[at], "[") {
		return nil
	}
	parts, _ := splitArgs(args[at][1:])
	argv := make([]string, 0, len(parts))
	for _, part := range parts {
		if value, ok := literal(part); ok {
			argv = append(argv, strings.Clone(value))
		}
	}
	return argv
}

var plainEscape = map[byte]byte{'n': 10, 't': 9, 'r': 13, 'v': 11, 'f': 12, 'a': 7, 'b': 8, '\\': '\\', '"': '"', '>': '>', '<': '<'}

func unescape(text string) string {
	if !strings.Contains(text, `\`) {
		return text
	}
	out := make([]byte, 0, len(text))
	for i := 0; i < len(text); i++ {
		if text[i] != '\\' || i+1 == len(text) {
			out = append(out, text[i])
			continue
		}
		i++
		if c := text[i]; c >= '0' && c <= '7' {
			value, n := 0, 0
			for ; n < 3 && i+n < len(text) && text[i+n] >= '0' && text[i+n] <= '7'; n++ {
				value = value*8 + int(text[i+n]-'0')
			}
			out = append(out, byte(value))
			i += n - 1
		} else if c == 'x' && i+2 < len(text) {
			var value byte
			fmt.Sscanf(text[i+1:i+3], "%02x", &value)
			out = append(out, value)
			i += 2
		} else if v, ok := plainEscape[c]; ok {
			out = append(out, v)
		} else {
			// Never matches a real name, so the path reads as missing and the run is not remembered.
			out = append(out, '\\', c)
		}
	}
	return string(out)
}
