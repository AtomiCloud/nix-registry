// once remembers that a check passed and does not run it again until something it reads changes.
//
// It never changes a verdict: only a pass (exit 0) is remembered, a run that changed the files it
// reads is not, and everything that could change the verdict is part of the key.
package main

import (
	"errors"
	"fmt"
	"os"
	"os/exec"
	"os/signal"
	"slices"
	"strings"
	"syscall"
)

var version = "dev"

const usage = `once: skip a check whose inputs have not changed since it last passed

usage:
  once files   [options] -- <command> [args]    remember by file content
  once commits [options] -- <command> [args]    remember by git commit; {range} in the command
                                                becomes the git-log range still to check
  once each    [options] -- <command> [args] {files} <file>...
                                                remember per file, for a check that judges every
                                                file by itself; --path names its config files
  once clear                                    forget every remembered pass of this repository

options:
  --name <name>    label in the output (default: the command's base name)
  --path <glob>    git pathspec of files the command reads, repeatable
                   (files: default is every file of the repository;
                   each and commits: the config files)
  --read <file>    also key on this file even when git ignores it, repeatable
  --stat <path>    also key on the identity and mtime of this path (e.g. node_modules), repeatable
  --env <NAME>     also key on this environment variable, repeatable

ONCE=off, or CI set to anything but "" / "false", always runs the command in full.
`

type options struct {
	mode  string
	name  string
	paths []string
	reads []string
	stats []string
	envs  []string
	argv  []string
}

func parse(args []string) (options, error) {
	var o options
	if len(args) == 0 {
		return o, errors.New("no mode given")
	}
	o.mode = args[0]
	if o.mode != "files" && o.mode != "each" && o.mode != "commits" {
		return o, fmt.Errorf("unknown mode %q", o.mode)
	}
	rest := args[1:]
	for len(rest) > 0 {
		flag := rest[0]
		if flag == "--" {
			o.argv = rest[1:]
			break
		}
		if len(rest) < 2 {
			return o, fmt.Errorf("%s needs a value", flag)
		}
		value := rest[1]
		if value == "" || value == "--" {
			return o, fmt.Errorf("%s needs a value", flag)
		}
		switch flag {
		case "--name":
			o.name = value
		case "--path":
			o.paths = append(o.paths, value)
		case "--read":
			o.reads = append(o.reads, value)
		case "--stat":
			o.stats = append(o.stats, value)
		case "--env":
			o.envs = append(o.envs, value)
		default:
			return o, fmt.Errorf("unknown option %q", flag)
		}
		rest = rest[2:]
	}
	if len(o.argv) == 0 {
		return o, errors.New("no command after --")
	}
	if o.mode == "commits" && !strings.Contains(strings.Join(o.argv, "\x00"), "{range}") {
		return o, errors.New("commits: the command must contain {range}")
	}
	if o.mode == "each" {
		if at := slices.Index(o.argv, filesMark); at < 1 {
			return o, errors.New("each: the command must be followed by {files}")
		}
	}
	if o.name == "" {
		o.name = o.argv[0][strings.LastIndex(o.argv[0], "/")+1:]
	}
	return o, nil
}

// disabled reports whether every check must run in full: a remembered pass is a local convenience,
// CI proves the whole thing every time.
func disabled() bool {
	if os.Getenv("ONCE") == "off" {
		return true
	}
	ci := os.Getenv("CI")
	return ci != "" && ci != "false"
}

func main() {
	args := os.Args[1:]
	if len(args) == 1 {
		switch args[0] {
		case "--version":
			fmt.Println("once " + version)
			return
		case "--help", "-h":
			fmt.Print(usage)
			return
		case "clear":
			if err := clearStore(); err != nil {
				fail(err)
			}
			return
		}
	}
	o, err := parse(args)
	if err != nil {
		fmt.Fprintf(os.Stderr, "❌ once: %v\n\n%s", err, usage)
		os.Exit(2)
	}
	if o.mode == "each" {
		os.Exit(runEach(o))
	}
	if o.mode == "commits" {
		os.Exit(runCommits(o))
	}
	os.Exit(runFiles(o))
}

func fail(err error) {
	fmt.Fprintf(os.Stderr, "❌ once: %v\n", err)
	os.Exit(2)
}

// uncached explains why a pass will not be remembered. The command still runs.
func uncached(o options, why error) {
	fmt.Fprintf(os.Stderr, "⚠️ once: %s runs in full: %v\n", o.name, why)
}

func runFiles(o options) int {
	if disabled() {
		return run(o.argv)
	}
	s, err := openStore()
	if err != nil {
		uncached(o, err)
		return run(o.argv)
	}
	before, err := filesKey(s.root, o)
	if err != nil {
		uncached(o, err)
		return run(o.argv)
	}
	if s.has(before) {
		fmt.Printf("✅ %s: nothing it reads changed since it last passed\n", o.name)
		return 0
	}
	code := run(o.argv)
	if code != 0 {
		return code
	}
	// A command that changed its own inputs passed on files that are gone; so did one during which
	// somebody else edited them.
	if after, err := filesKey(s.root, o); err == nil && after == before {
		s.put(before)
	}
	return 0
}

// run executes the command with this process's own streams and returns its exit code.
func run(argv []string) int {
	cmd := exec.Command(argv[0], argv[1:]...)
	cmd.Stdin, cmd.Stdout, cmd.Stderr = os.Stdin, os.Stdout, os.Stderr
	signals := make(chan os.Signal, 4)
	signal.Notify(signals, os.Interrupt, syscall.SIGTERM, syscall.SIGHUP)
	defer signal.Stop(signals)
	if err := cmd.Start(); err != nil {
		fmt.Fprintf(os.Stderr, "❌ once: could not start %s: %v\n", argv[0], err)
		return 127
	}
	go func() {
		for s := range signals {
			_ = cmd.Process.Signal(s)
		}
	}()
	err := cmd.Wait()
	var exit *exec.ExitError
	if errors.As(err, &exit) {
		if status, ok := exit.Sys().(syscall.WaitStatus); ok && status.Signaled() {
			return 128 + int(status.Signal())
		}
		return exit.ExitCode()
	}
	if err != nil {
		fmt.Fprintf(os.Stderr, "❌ once: %s: %v\n", argv[0], err)
		return 1
	}
	return 0
}
