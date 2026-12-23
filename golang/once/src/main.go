// once remembers that a check passed and does not run it again until something it reads changes.
//
// It never changes a verdict. The first run is traced, so what the check reads is known, not
// declared. Only a pass is remembered, and any doubt means the check runs.
package main

import (
	"errors"
	"fmt"
	"os"
	"slices"
	"strings"
)

var version = "dev"

const usage = `once: skip a check when nothing it reads has changed since it last passed

usage:
  once files   [options] -- <command> [args]    the check as a whole
  once each    [options] -- <command> [args] {files} <file>...
                                                a check that judges every file by itself:
                                                only files that have not passed yet
  once commits [options] -- <command> [args]    a check of git history: {range} in the command
                                                becomes the git-log range not checked yet
  once inputs  [--name <name>]                  what the remembered passes stand on, as JSON
  once trace   --out <file> -- <command> [args] what a command looks at, as JSON; remembers nothing
  once clear                                    forget every pass of this repository

options:
  --name <name>    label in the output (default: the command's base name)
  --env <NAME>     also hand this environment variable to the command; repeatable
  --own <dir>      a folder that belongs to the check, its cache or its output: not an input;
                   repeatable
  --offline        run it without a network, so that the network cannot matter
  --path <path>    each: a judged file, or folder of files, that also decides about other files;
                   repeatable

What a check reads is traced, not declared (Linux). When that is not possible, or anything is in
doubt, the check runs in full and is not remembered. ONCE=off, or CI set to anything but "" or
"false", runs the command as if once were not there.
`

type options struct {
	mode    string
	name    string
	paths   []string
	owns    []string
	offline bool
	envs    []string
	argv    []string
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
		if flag == "--offline" {
			o.offline, rest = true, rest[1:]
			continue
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
		case "--own":
			o.owns = append(o.owns, value)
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
	if o.mode != "each" && len(o.paths) > 0 {
		return o, errors.New("--path is only for each: what a check reads is traced")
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
	if len(args) > 0 && args[0] == handoverArg {
		if err := startCommand(args[1:]); err != nil {
			fail(err)
		}
	}
	if len(args) == 1 {
		switch args[0] {
		case "--version":
			fmt.Println("once " + version)
			return
		case "--help", "-h":
			fmt.Print(usage)
			return
		case "clear":
			if err := clearMemory(); err != nil {
				fail(err)
			}
			return
		}
	}
	if len(args) > 0 && (args[0] == "inputs" || args[0] == "trace") {
		if err := inspect(args); err != nil {
			fail(err)
		}
		return
	}
	o, err := parse(args)
	if err != nil {
		fmt.Fprintf(os.Stderr, "❌ once: %v\n\n%s", err, usage)
		os.Exit(2)
	}
	if disabled() {
		os.Exit(plain(withRange(withoutMark(o), everything)))
	}
	switch o.mode {
	case "each":
		os.Exit(runEach(o))
	case "commits":
		os.Exit(runCommits(o))
	}
	os.Exit(runFiles(o))
}

func fail(err error) {
	fmt.Fprintf(os.Stderr, "❌ once: %v\n", err)
	os.Exit(2)
}
