package lib

// T has a method that only dead code could call.
type T struct{}

// Dead is never called.
func (T) Dead() int { return onlyTest() }

func dead() int { return 1 }

func onlyTest() int { return 2 }

// Generic is never called.
func Generic[E any](e E) E { return e }
