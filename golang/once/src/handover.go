package main

import (
	"errors"
	"os"
	"os/exec"
	"syscall"
)

// The tracer lives as long as any process the command leaves behind, and it would keep the caller's
// error stream open all that time: a caller that reads to the end would hang. So the tracer gets
// none, and the command receives the real one through a socket, just before it starts.

// handoverArg starts this program as the go-between: once <handoverArg> online|offline <program> <argv...>.
const handoverArg = "__start"

// handover returns the command line to trace, and the socket it finds as handle 3.
func handover(argv []string, offline bool) ([]string, *os.File, error) {
	self, err := os.Executable()
	if err != nil {
		return nil, nil, err
	}
	program, err := exec.LookPath(argv[0])
	if err != nil {
		return nil, nil, err
	}
	pair, err := syscall.Socketpair(syscall.AF_UNIX, syscall.SOCK_STREAM, 0)
	if err != nil {
		return nil, nil, err
	}
	syscall.CloseOnExec(pair[0])
	syscall.CloseOnExec(pair[1])
	err = syscall.Sendmsg(pair[0], []byte{1}, syscall.UnixRights(int(os.Stderr.Fd())), nil, 0)
	_ = syscall.Close(pair[0])
	theirs := os.NewFile(uintptr(pair[1]), "stderr")
	if err != nil {
		theirs.Close()
		return nil, nil, err
	}
	network := "online"
	if offline {
		network = "offline"
	}
	return append([]string{self, handoverArg, network, program}, argv...), theirs, nil
}

// startCommand is the go-between: it takes the error stream and becomes the command.
func startCommand(args []string) error {
	if len(args) < 3 {
		return errors.New("nothing to start")
	}
	rights := make([]byte, 64)
	_, n, _, _, err := syscall.Recvmsg(3, make([]byte, 1), rights, 0)
	if err != nil {
		return err
	}
	messages, err := syscall.ParseSocketControlMessage(rights[:n])
	if err != nil || len(messages) != 1 {
		return errors.New("no error stream was handed over")
	}
	fds, err := syscall.ParseUnixRights(&messages[0])
	if err != nil || len(fds) != 1 {
		return errors.New("no error stream was handed over")
	}
	if err := replaceStderr(fds[0]); err != nil {
		return err
	}
	_ = syscall.Close(fds[0])
	_ = syscall.Close(3)
	if args[0] == "offline" {
		if err := goOffline(); err != nil {
			return err
		}
	}
	return syscall.Exec(args[1], args[2:], os.Environ())
}
