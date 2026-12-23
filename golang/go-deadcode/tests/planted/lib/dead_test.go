package lib

import "testing"

func TestOnlyTest(t *testing.T) {
	if onlyTest() != 2 {
		t.Fatal("not two")
	}
}

func deadInTest() {}
