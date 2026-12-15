package device

import (
	"time"

	"github.com/TIANLI0/THRM/internal/types"
)

// Measurement age only: never retire a native handle or infer a disconnect
// from silence. The existing monitor remains its sole owner until actual exit.
const hidFanFreshnessWindow = 4 * hidLinkAliveWindow

func fanDataFresh(data *types.FanData, now time.Time) bool {
	return data != nil && !data.SampledAt.IsZero() && now.Sub(data.SampledAt) < hidFanFreshnessWindow
}

func (m *Manager) expireFanData(generation uint64, now time.Time) {
	if m.connectionGen.Load() != generation {
		return
	}
	data := m.currentFanData.Load()
	if data != nil && !fanDataFresh(data, now) && m.currentFanData.CompareAndSwap(data, nil) && m.onFanDataUpdate != nil {
		m.onFanDataUpdate(nil)
	}
}
