package main

import "syscall"

func changeTime(st *syscall.Stat_t) int64 { return st.Ctimespec.Nano() }

func replaceStderr(fd int) error { return syscall.Dup2(fd, 2) }

func goOffline() error { return syscall.ENOTSUP }
