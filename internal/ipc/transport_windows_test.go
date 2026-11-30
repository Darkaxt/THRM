//go:build windows

package ipc

import "testing"

func TestNativePipeRestartAfterClientClose(t *testing.T) {
	s := NewServer(func(Request) Response { return Response{Success: true} }, testLogger{})
	defer s.Stop()
	for cycle := 0; cycle < 20; cycle++ {
		if err := s.Start(); err != nil {
			t.Fatalf("restart %d: %v", cycle, err)
		}
		c := NewClient(testLogger{})
		if err := c.Connect(); err != nil {
			t.Fatal(err)
		}
		resp, err := c.SendRequest(ReqPing, nil)
		c.Close()
		s.Stop()
		if err != nil || resp == nil || !resp.Success {
			t.Fatalf("native request %d: response=%v error=%v", cycle, resp, err)
		}
	}
}

func TestNativePipeRejectsExistingOwner(t *testing.T) {
	first, _, err := listenIPC()
	if err != nil {
		t.Fatal(err)
	}
	defer first.Close()
	second, _, err := listenIPC()
	if second != nil {
		_ = second.Close()
	}
	if err == nil {
		t.Fatal("second listener took an already owned native pipe")
	}
}
