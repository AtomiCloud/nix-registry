package main

// A real command whose name ends in .test, and a function that is stored but never called. The
// production program has no reflect, so it must report the function; the tests bring reflect in.
var hook func()

func neverCalled() {}

func main() { hook = neverCalled }
