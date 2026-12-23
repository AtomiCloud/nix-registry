package main

import (
	"crypto/sha256"
	"encoding/hex"
	"fmt"
	"path/filepath"
	"slices"
)

// filesMark separates the command from the file names a hook runner appends.
const filesMark = "{files}"

// maxFiles is how many per-file passes one command remembers.
const maxFiles = 20000

// runEach is for a check that judges every file by itself, such as a formatter: it runs the command
// on just the files that have not passed yet with this content, command and config.
func runEach(o options) int {
	at := slices.Index(o.argv, filesMark)
	command, files := o.argv[:at], o.argv[at+1:]
	full := func() int { return run(slices.Concat(command, files)) }
	if disabled() || len(files) == 0 {
		return full()
	}
	s, err := openStore()
	if err != nil {
		uncached(o, err)
		return full()
	}
	// The key covers the command and the config, not the file list.
	keyed := o
	keyed.argv = command
	key, err := configKey(s, keyed)
	if err != nil {
		uncached(o, err)
		return full()
	}
	known := s.set(key)
	passed := map[string]bool{}
	for _, id := range known {
		passed[id] = true
	}
	ids := map[string]string{}
	var left []string
	for _, file := range files {
		id, err := fileID(file)
		if err != nil {
			uncached(o, err)
			return full()
		}
		ids[file] = id
		if !passed[id] {
			left = append(left, file)
		}
	}
	if len(left) == 0 {
		fmt.Printf("✅ %s: none of %d files changed since they last passed\n", o.name, len(files))
		return 0
	}
	code := run(slices.Concat(command, left))
	if code != 0 {
		return code
	}
	// Neither a new config nor a rewritten file was what passed.
	if after, err := configKey(s, keyed); err != nil || after != key {
		return 0
	}
	fresh := map[string]bool{}
	for _, file := range files {
		if id, err := fileID(file); err == nil && id == ids[file] {
			fresh[id] = true
		}
	}
	s.putSet(key, fresh, known, maxFiles)
	return 0
}

// configKey covers the command and the files that decide what it accepts.
func configKey(s *store, o options) (string, error) {
	h := sha256.New()
	if len(o.paths) == 0 {
		if err := commandKey(h, s.root, o); err != nil {
			return "", err
		}
		return hex.EncodeToString(h.Sum(nil)), nil
	}
	return hashFiles(s.root, o, true)
}

func fileID(path string) (string, error) {
	mode, id, err := blobID(path, 64)
	if err != nil {
		return "", err
	}
	h := sha256.New()
	field(h, filepath.Clean(path), mode, id)
	return hex.EncodeToString(h.Sum(nil))[:40], nil
}
