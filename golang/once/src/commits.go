package main

import (
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"sort"
	"strings"
)

// everything is the range that means "all history": the one a scanner uses when given none.
const everything = "--full-history --all"

// maxRange keeps the range below Linux's 128 KiB limit for one argument.
const maxRange = 120 * 1024

// maxTips is how many branch tips one command remembers.
const maxTips = 1000

// runCommits checks only commits that no earlier pass of the same command covered. A commit never
// changes, so a commit that was clean stays clean under the same tool and the same config.
func runCommits(o options) int {
	full := func() int { return run(withRange(o.argv, everything)) }
	if disabled() {
		return full()
	}
	s, err := openStore()
	if err != nil {
		uncached(o, err)
		return full()
	}
	key, err := commitsKey(s, o)
	if err != nil {
		uncached(o, err)
		return full()
	}
	// Read the tips before the run: a commit made while it runs is checked next time.
	tips, err := currentTips(s.root)
	if err != nil {
		uncached(o, err)
		return full()
	}
	seen := s.set(key)
	span := everything
	if len(seen) > 0 {
		left, err := git(s.root, append([]string{"rev-list", "--all", "--max-count=1", "--ignore-missing", "--not"}, seen...)...)
		if err != nil {
			uncached(o, err)
			return full()
		}
		if len(left) == 0 {
			fmt.Printf("✅ %s: no commit since it last passed\n", o.name)
			return 0
		}
		span += " --ignore-missing --not " + strings.Join(seen, " ")
		if len(span) > maxRange {
			span = everything
		}
	}
	code := run(withRange(o.argv, span))
	if code == 0 {
		s.putSet(key, tips, seen, maxTips)
	}
	return code
}

func withRange(argv []string, span string) []string {
	out := make([]string, len(argv))
	for i, a := range argv {
		out[i] = strings.ReplaceAll(a, "{range}", span)
	}
	return out
}

func commitsKey(s *store, o options) (string, error) {
	h := sha256.New()
	if err := commandKey(h, s.root, o); err != nil {
		return "", err
	}
	// The config files decide what counts as a finding.
	for _, spec := range o.paths {
		sum, err := contentSum(filepath.Join(s.root, spec))
		if errors.Is(err, os.ErrNotExist) {
			sum = "absent"
		} else if err != nil {
			return "", err
		}
		field(h, "path", spec, sum)
	}
	// Deepening a shallow clone brings in commits below ones already checked.
	sum, err := contentSum(filepath.Join(s.common, "shallow"))
	if errors.Is(err, os.ErrNotExist) {
		sum = "complete"
	} else if err != nil {
		return "", err
	}
	field(h, "shallow", sum)
	return hex.EncodeToString(h.Sum(nil)), nil
}

func currentTips(root string) (map[string]bool, error) {
	out, err := git(root, "rev-parse", "--all", "HEAD")
	if err != nil {
		return nil, err
	}
	set := map[string]bool{}
	for _, id := range strings.Fields(string(out)) {
		set[id] = true
	}
	return set, nil
}

func sorted(set map[string]bool) []string {
	out := make([]string, 0, len(set))
	for id := range set {
		out = append(out, id)
	}
	sort.Strings(out)
	return out
}
