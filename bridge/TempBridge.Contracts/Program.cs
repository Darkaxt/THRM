using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;
using Newtonsoft.Json.Linq;

namespace THRM.TempBridge.Contracts
{
    internal static class ContractRunner
    {
        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        public static int Main()
        {
            try
            {
                var asleep = new GpuPowerStateGate(new[] { @"PCI\VEN_10DE&TEST" }, true);
                var awake = new GpuPowerStateGate(Array.Empty<string>(), false);
                Check(asleep.ShouldSkip(HardwareType.GpuNvidia, @"pci\ven_10de&test"), "Device identity must be case insensitive");
                Check(!asleep.ShouldSkip(HardwareType.GpuNvidia, "other"), "Awake device must not inherit another device's D3 state");
                Check(!new GpuPowerStateGate(new[] { "sleeping" }, false).ShouldSkip(HardwareType.GpuNvidia, null), "Unknown device must not be suppressed when not all NVIDIA devices sleep");
                foreach (HardwareType type in new[] { HardwareType.Cpu, HardwareType.GpuAmd, HardwareType.GpuIntel })
                    Check(!asleep.ShouldSkip(type, null), "Non-NVIDIA hardware must be preserved");

                var cpu = new TestHardware(HardwareType.Cpu, "CPU", 70);
                var gpu = new TestHardware(HardwareType.GpuNvidia, "NVIDIA", 60);
                var computer = new TestComputer(cpu, gpu);
                var full = new TemperatureSelection();
                var sleeping = Program.GetTemperatureDataUnsafe(computer, full, asleep);
                Check(cpu.Updates == 1 && gpu.Updates == 0, "D3 hardware was refreshed or CPU was skipped");
                Check(sleeping.Success && sleeping.CpuTemp == 71 && sleeping.GpuTemp == 0 && sleeping.GpuPower == 0, "D3 cached temperature/power leaked into fresh sample");
                Check(sleeping.GpuSensors.Length == 0 && sleeping.GpuPowerSensors.Length == 0 && sleeping.GpuDevices.Length == 1 && sleeping.GpuDevices[0].Sensors.Length == 0, "Full D3 sensor lists must be empty while model identity remains");

                var compact = new TemperatureSelection { Compact = true, GpuDevice = sleeping.SelectedGpuDevice };
                var compactSleeping = Program.GetTemperatureDataUnsafe(computer, compact, asleep);
                Check(gpu.Updates == 0 && compactSleeping.GpuTemp == 0 && compactSleeping.GpuPower == 0 && !compactSleeping.Compact && compactSleeping.GpuDevices[0].Sensors.Length == 0, "Compact/manual GPU path must return the changed empty catalog");
                var resumed = Program.GetTemperatureDataUnsafe(computer, full, awake);
                Check(gpu.Updates == 1 && resumed.GpuTemp == 61 && resumed.GpuPower == 41, "Awake sampling did not resume with newly updated values");
                Check(resumed.SelectedGpuDevice == sleeping.SelectedGpuDevice && resumed.GpuModel == sleeping.GpuModel, "Sleep/wake changed GPU identity");
                var compactAwake = Program.GetTemperatureDataUnsafe(computer, compact, awake);
                Check(compactAwake.Compact && compactAwake.GpuTemp == 62 && compactAwake.GpuDevices == null, "Normal awake compact sampling changed");

                var intel = new TestHardware(HardwareType.GpuIntel, "Intel", 40);
                var hybrid = Program.GetTemperatureDataUnsafe(new TestComputer(cpu, gpu, intel), full, asleep);
                Check(hybrid.GpuTemp == 41 && intel.Updates == 1 && gpu.Updates == 2, "Automatic selection did not choose the awake Intel GPU");
                var json = JObject.FromObject(resumed);
                foreach (string key in new[] { "CpuTemp", "GpuTemp", "CpuPower", "GpuPower", "SelectedGpuDevice", "GpuDevices", "Success", "UpdateTime" })
                    Check(json[key] != null, "Bridge wire field missing: " + key);

                // Calls only SetupAPI/cfgmgr32 metadata. No Computer.Open, NVAPI,
                // PawnIO, driver/configuration write or second monitor process.
                var native = GpuPowerStateGate.Capture(computer);
                Console.WriteLine("D3/full/compact/wake/device-selection/wire contracts passed; native metadata snapshot captured, skip=" + native.ShouldSkip(gpu));
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }

    internal sealed class TestComputer : IComputer
    {
        public TestComputer(params IHardware[] hardware) { Hardware = new List<IHardware>(hardware); }
        public IList<IHardware> Hardware { get; }
        public bool IsBatteryEnabled => false;
        public bool IsControllerEnabled => false;
        public bool IsCpuEnabled => true;
        public bool IsGpuEnabled => true;
        public bool IsPowerMonitorEnabled => false;
        public bool IsMemoryEnabled => false;
        public bool IsMotherboardEnabled => false;
        public bool IsNetworkEnabled => false;
        public bool IsPsuEnabled => false;
        public bool IsStorageEnabled => false;
        public event HardwareEventHandler HardwareAdded { add { } remove { } }
        public event HardwareEventHandler HardwareRemoved { add { } remove { } }
        public string GetReport() => "test";
        public void Accept(IVisitor visitor) { visitor.VisitComputer(this); }
        public void Traverse(IVisitor visitor) { foreach (IHardware hardware in Hardware) hardware.Accept(visitor); }
    }

    internal sealed class TestHardware : IHardware
    {
        private readonly TestSensor temperature;
        private readonly TestSensor power;
        public TestHardware(HardwareType type, string name, float value)
        {
            HardwareType = type; Name = name;
            temperature = new TestSensor(this, SensorType.Temperature, "Core", value);
            power = new TestSensor(this, SensorType.Power, "Package Power", 40);
        }
        public int Updates { get; private set; }
        public HardwareType HardwareType { get; }
        public Identifier Identifier => null;
        public string Name { get; set; }
        public IHardware Parent => null;
        public ISensor[] Sensors => new ISensor[] { temperature, power };
        public IHardware[] SubHardware => Array.Empty<IHardware>();
        public IDictionary<string, string> Properties => new Dictionary<string, string>();
        public event SensorEventHandler SensorAdded { add { } remove { } }
        public event SensorEventHandler SensorRemoved { add { } remove { } }
        public void Update() { Updates++; temperature.Current++; power.Current++; }
        public void Close() { }
        public string GetReport() => "test";
        public void Accept(IVisitor visitor) { visitor.VisitHardware(this); }
        public void Traverse(IVisitor visitor) { foreach (ISensor sensor in Sensors) sensor.Accept(visitor); }
    }

    internal sealed class TestSensor : ISensor
    {
        public TestSensor(IHardware hardware, SensorType type, string name, float value) { Hardware = hardware; SensorType = type; Name = name; Current = value; }
        public float Current;
        public IControl Control => null;
        public IHardware Hardware { get; }
        public Identifier Identifier => null;
        public int Index => 0;
        public bool IsDefaultHidden => false;
        public float? Max => Current;
        public float? Min => Current;
        public string Name { get; set; }
        public IReadOnlyList<IParameter> Parameters => Array.Empty<IParameter>();
        public SensorType SensorType { get; }
        public float? Value => Current;
        public IEnumerable<SensorValue> Values => Array.Empty<SensorValue>();
        public TimeSpan ValuesTimeWindow { get; set; }
        public void ResetMin() { }
        public void ResetMax() { }
        public void ClearValues() { }
        public void Accept(IVisitor visitor) { visitor.VisitSensor(this); }
        public void Traverse(IVisitor visitor) { }
    }
}
