package ipc

import (
	"net"
	"sync"
	"testing"
)

// Closing the native handle can overlap a Stop call. Channels control the exact
// transition so this regression does not depend on scheduler speed or sleeps.
type heldCloseConn struct {
	net.Conn
	entered chan struct{}
	release chan struct{}
	once    sync.Once
}

func (c *heldCloseConn) Close() error {
	c.once.Do(func() { close(c.entered) })
	<-c.release
	return c.Conn.Close()
}

func TestClosingClientRemainsOwnedUntilHandleReleased(t *testing.T) {
	a, b := net.Pipe()
	defer b.Close()
	c := &heldCloseConn{Conn: a, entered: make(chan struct{}), release: make(chan struct{})}
	s := NewServer(func(Request) Response { return Response{Success: true} }, testLogger{})
	state := &clientState{conn: c, closed: make(chan struct{})}
	s.clients[c] = state
	closed := make(chan struct{})
	go func() { s.closeClient(state); close(closed) }()
	<-c.entered
	owned := s.HasClients()
	close(c.release)
	<-closed
	if !owned {
		t.Fatal("native handle lost from server ownership before Close completed")
	}
	if s.HasClients() {
		t.Fatal("completed close remains registered")
	}
}

// Return an accepted connection after listener Close to reproduce the admission
// race. Stop must join that accept and its native close, even though no client
// reader/writer was started.
type lateAcceptListener struct {
	conn    net.Conn
	entered chan struct{}
	closed  chan struct{}
	once    sync.Once
}

func (l *lateAcceptListener) Accept() (net.Conn, error) {
	close(l.entered)
	<-l.closed
	return l.conn, nil
}
func (l *lateAcceptListener) Close() error   { l.once.Do(func() { close(l.closed) }); return nil }
func (l *lateAcceptListener) Addr() net.Addr { return l.conn.LocalAddr() }

func TestStopJoinsLateAcceptBeforeReturning(t *testing.T) {
	a, b := net.Pipe()
	defer b.Close()
	c := &heldCloseConn{Conn: a, entered: make(chan struct{}), release: make(chan struct{})}
	l := &lateAcceptListener{conn: c, entered: make(chan struct{}), closed: make(chan struct{})}
	s := NewServer(func(Request) Response { return Response{Success: true} }, testLogger{})
	s.listener, s.running, s.acceptDone = l, true, make(chan struct{})
	go s.acceptConnections(l, s.acceptDone)
	<-l.entered
	stopped := make(chan struct{})
	go func() { s.Stop(); close(stopped) }()
	<-c.entered
	returned := false
	select {
	case <-stopped:
		returned = true
	default:
	}
	close(c.release)
	<-stopped
	if returned {
		t.Fatal("Stop returned while a late accepted native handle was still closing")
	}
	if s.HasClients() {
		t.Fatal("connection admitted after server stopped")
	}
}
