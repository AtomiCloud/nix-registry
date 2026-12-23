package main

import (
	"runtime"
	"syscall"
	"unsafe"
)

func changeTime(st *syscall.Stat_t) int64 { return st.Ctim.Nano() }

func replaceStderr(fd int) error { return syscall.Dup3(fd, 2, 0) }

// goOffline makes every new internet socket of this process and its children fail, as on a machine
// without a network. It needs no rights and cannot be undone.
func goOffline() error {
	const (
		loadWord, jumpEqual, ret        = 0x20, 0x15, 0x06 // BPF_LD|W|ABS, BPF_JMP|JEQ|K, BPF_RET|K
		allow, fail                     = 0x7fff0000, 0x00050000
		noNewPrivs, setSeccomp, filters = 38, 22, 2
	)
	filter := []syscall.SockFilter{
		{Code: loadWord, K: 0}, // the call's number
		{Code: jumpEqual, Jf: 3, K: syscall.SYS_SOCKET},
		{Code: loadWord, K: 16}, // its first argument, the address family
		{Code: jumpEqual, Jt: 2, K: syscall.AF_INET},
		{Code: jumpEqual, Jt: 1, K: syscall.AF_INET6},
		{Code: ret, K: allow},
		{Code: ret, K: fail | uint32(syscall.EAFNOSUPPORT)},
	}
	program := syscall.SockFprog{Len: uint16(len(filter)), Filter: &filter[0]}
	// The filter belongs to this thread, and the command is started from it.
	runtime.LockOSThread()
	if _, _, e := syscall.RawSyscall6(syscall.SYS_PRCTL, noNewPrivs, 1, 0, 0, 0, 0); e != 0 {
		return e
	}
	if _, _, e := syscall.RawSyscall(syscall.SYS_PRCTL, setSeccomp, filters, uintptr(unsafe.Pointer(&program))); e != 0 {
		return e
	}
	return nil
}
