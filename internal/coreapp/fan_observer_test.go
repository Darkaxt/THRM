package coreapp

import (
	"fmt"
	"os"
	"testing"

	"github.com/TIANLI0/THRM/internal/ipc"
)

func TestFanExpiryReachesNativeObserverWithoutDisconnect(t *testing.T) {
	t.Setenv(ipc.EnvPipeName, fmt.Sprintf("THRM-fan-expiry-%d", os.Getpid()))
	server := ipc.NewServer(func(ipc.Request) ipc.Response { return ipc.Response{Success: true} }, nil)
	if err := server.Start(); err != nil {
		t.Fatal(err)
	}
	defer server.Stop()
	observer := ipc.NewClient(nil)
	if err := observer.Connect(); err != nil {
		t.Fatal(err)
	}
	defer observer.Close()
	received := make(chan ipc.Event, 2)
	observer.SetEventHandler(func(event ipc.Event) { received <- event })
	if _, err := observer.SendRequest(ipc.ReqPing, nil); err != nil {
		t.Fatal(err)
	}
	a := &CoreApp{ipcServer: server, isConnected: true}
	a.onFanDataUpdate(nil)
	expired := <-received
	if expired.Type != ipc.EventFanDataUpdate || string(expired.Data) != "null" || !a.isConnected {
		t.Fatalf("expiry altered connection or failed to invalidate observer: %+v", expired)
	}
	if response, err := observer.SendRequest(ipc.ReqPing, nil); err != nil || !response.Success {
		t.Fatalf("expiry disconnected the observer: %v", err)
	}
}
