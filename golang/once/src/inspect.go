package main

import (
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"slices"
)

func withoutMark(o options) []string {
	if o.mode != "each" {
		return o.argv
	}
	at := slices.Index(o.argv, filesMark)
	return slices.Concat(o.argv[:at], o.argv[at+1:])
}

// inspect prints what once knows, for people and for other tools.
func inspect(args []string) error {
	o := options{name: ""}
	out := ""
	rest := args[1:]
	for len(rest) > 1 && rest[0] != "--" {
		switch rest[0] {
		case "--name":
			o.name = rest[1]
		case "--out":
			out = rest[1]
		default:
			return errors.New("unknown option " + rest[0])
		}
		rest = rest[2:]
	}
	if args[0] == "inputs" {
		if len(rest) > 0 || out != "" {
			return errors.New("inputs takes only --name <name>")
		}
		return printInputs(o.name)
	}
	if out == "" || len(rest) < 2 {
		return errors.New("trace needs --out <file> -- <command>")
	}
	if _, err := exec.LookPath(rest[1]); err != nil {
		fmt.Fprintf(os.Stderr, "❌ once: %v\n", err)
		os.Exit(127)
	}
	code, err := recordTrace(rest[1:], out)
	if err != nil {
		return err
	}
	os.Exit(code)
	return nil
}

func printInputs(name string) error {
	p, err := findPlace()
	if err != nil {
		return err
	}
	dirs, _ := filepath.Glob(filepath.Join(p.common, "once", "*"))
	all := []pass{}
	for _, dir := range dirs {
		for _, p := range readPasses(dir) {
			if name == "" || p.Name == name {
				all = append(all, p)
			}
		}
	}
	e := json.NewEncoder(os.Stdout)
	e.SetEscapeHTML(false)
	return e.Encode(all)
}

// recordTrace writes every process and every look, in the order they happened.
func recordTrace(argv []string, out string) (int, error) {
	tmp, err := os.MkdirTemp("", "once-")
	if err != nil {
		return 0, err
	}
	defer os.RemoveAll(tmp)
	w := newWatcher(&place{}, nil)
	events := []event{}
	w.reader.emit = func(e event) {
		if n := len(events); n == 0 || events[n-1] != e {
			events = append(events, e)
		}
	}
	code, err := w.trace(argv, os.Environ(), tmp)
	if err != nil {
		return 0, err
	}
	for reason := range w.why {
		events = append(events, event{Kind: opaque, Path: reason})
	}
	body, err := canonical(map[string]any{"processes": w.reader.all, "events": events})
	if err != nil {
		return 0, err
	}
	return code, writeFile(out, body)
}
