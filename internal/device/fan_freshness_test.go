package device

import (
	"testing"
	"time"

	"github.com/TIANLI0/THRM/internal/deviceproto"
	"github.com/TIANLI0/THRM/internal/types"
)

func TestFanExpiryPreservesConnectionAndRecoversOnStatus(t *testing.T) {
	now := time.Now()
	m := &Manager{isConnected: true, deviceType: types.DeviceTypeHID}
	m.connectionGen.Store(7)
	m.linkHealth.reset(7)
	status := deviceproto.BuildFrame(deviceproto.CmdStatusNotify, 0x6C, 0, 0, 0x60, 9, 0x60, 9)
	data := m.parseFanData(status, len(status))
	data.SampledAt = now
	m.currentFanData.Store(data)
	m.linkHealth.record(7, false, status, now)
	invalidations := 0
	m.onFanDataUpdate = func(sample *types.FanData) {
		if sample != nil {
			t.Fatal("expiry invented a measurement")
		}
		invalidations++
	}
	end := now.Add(hidFanFreshnessWindow)
	m.expireFanData(7, end.Add(-time.Millisecond))
	if m.currentFanData.Load() != data {
		t.Fatal("fresh data cleared early")
	}
	// ACKs and invalid/short status frames cannot refresh an old RPM sample.
	m.linkHealth.record(7, false, deviceproto.BuildFrame(deviceproto.CmdQueryWorkMode, 5), end)
	m.linkHealth.record(7, false, deviceproto.BuildFrame(deviceproto.CmdStatusNotify, 0x6C), end)
	m.expireFanData(7, end)
	m.expireFanData(7, end.Add(time.Hour))
	if invalidations != 1 || m.currentFanData.Load() != nil || !m.IsConnected() || m.connectionGen.Load() != 7 {
		t.Fatal("expiry must invalidate once without changing connection ownership")
	}
	m.linkHealth.record(7, false, status, end)
	data = m.parseFanData(status, len(status))
	m.currentFanData.Store(data)
	if m.GetCurrentFanData() != data {
		t.Fatal("real status did not restore cached measurement")
	}
	m.expireFanData(6, end.Add(time.Hour))
	if m.currentFanData.Load() != data {
		t.Fatal("old generation invalidated new data")
	}
}

func TestFanStatusReadCannotReturnStaleCachedRPM(t *testing.T) {
	m := &Manager{deviceType: types.DeviceTypeHID}
	m.connectionGen.Store(7)
	m.linkHealth.reset(7)
	status := deviceproto.BuildFrame(deviceproto.CmdStatusNotify, 0x68, 0, 0, 0x60, 9, 0x60, 9)
	data := m.parseFanData(status, len(status))
	data.SampledAt = time.Now().Add(-hidFanFreshnessWindow)
	m.currentFanData.Store(data)
	// Even valid status observed while a writer held the device lock must not
	// make an older cached sample look newly measured.
	m.linkHealth.record(7, false, status, time.Now())
	if m.GetCurrentFanData() != nil {
		t.Fatal("status API returned an old RPM before the monitor invalidated it")
	}
}
