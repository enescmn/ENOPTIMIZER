using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
namespace Enoptimizer.Core;

public sealed record CpuInfo(string Name, int Cores, int Threads, string Socket, int BaseMhz, string Vendor, int L3Kb);
public sealed record GpuInfo(string Name, string Vendor, string Driver, DateTime? DriverDate, long VramBytes, string PnpId);
public sealed record RamModule(string Slot, string Manufacturer, string Part, long Bytes, int RatedMhz, int ConfiguredMhz, string Type, string Bank);
public sealed record DiskInfo(int Index, string Model, string Media, string Bus, long Bytes, string Health, string Serial, string Firmware) { public string HealthText => L.Id("health", Health); }
public sealed record MonitorInfo(string Name, string Maker, string Model, string Serial, int Year, string DeviceName, int W, int H, int Hz, string PnpId, byte[] Edid, double Inches)
{
    public string FullName => Name == "" ? $"{Maker} {Model}".Trim() : Name.StartsWith(Maker, StringComparison.OrdinalIgnoreCase) ? Name : $"{Maker} {Name}".Trim();
}
public sealed record NetAdapter(string Name, string Desc, string Mac, bool Up, long SpeedBps, string Kind);
public sealed class HardwareProfile
{
    public DateTime Scanned = DateTime.Now;
    public CpuInfo Cpu = new("", 0, 0, "", 0, "", 0);
    public List<GpuInfo> Gpus = new(); public List<RamModule> Ram = new(); public int RamSlots; public long RamBytes;
    public string PcMaker = "", PcModel = "", BoardMaker = "", Board = "", Bios = "", BiosMaker = ""; public DateTime? BiosDate;
    public List<DiskInfo> Disks = new(); public List<MonitorInfo> Monitors = new(); public List<NetAdapter> Nets = new();
    public string Os = "", OsBuild = "", OsDisplay = ""; public int Build; public DateTime? Installed; public bool IsLaptop;
    public string RamType => Ram.FirstOrDefault()?.Type ?? "";
    public GpuInfo? MainGpu => Gpus.OrderByDescending(g => g.VramBytes).FirstOrDefault();
}

public static class Inventory
{
    static HardwareProfile? _last; static readonly SemaphoreSlim Gate = new(1, 1);
    public static HardwareProfile? Last => _last;
    /// <summary>"Gigabyte Technology Co., Ltd." becomes "Gigabyte".</summary>
    public static string Company(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"[\s,]*\b(Technology|COMPUTER|Computer|International|Electronics|Co\.?|Corp\.?|Corporation|Inc\.?|INC\.?|Ltd\.?|LTD\.?|Limited)(?=[\s,.]|$)[\s,.]*", " ").Trim() is { Length: > 1 } r ? r : s;
    public static async Task<HardwareProfile> Get(bool force = false, Action<string>? step = null)
    {
        if (!force && _last != null && _last.Scanned > DateTime.Now.AddHours(-Store.S.HardwareRescanHours)) return _last;
        await Gate.WaitAsync();
        try { if (!force && _last != null && _last.Scanned > DateTime.Now.AddHours(-Store.S.HardwareRescanHours)) return _last; return _last = await Task.Run(() => Scan(step)); } finally { Gate.Release(); }
    }
    static string GpuVendor(string s) => s.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA" : s.Contains("AMD", StringComparison.OrdinalIgnoreCase) || s.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || s.Contains("Advanced Micro") ? "AMD" : s.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" : "Other";
    public static string RamTypeName(long smbios) => smbios switch { 20 => "DDR", 21 => "DDR2", 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => "" };

    static HardwareProfile Scan(Action<string>? step)
    {
        var h = new HardwareProfile();
        step?.Invoke(L.T("inventory.processor"));
        h.Cpu = Wmi.Try("SELECT Name,NumberOfCores,NumberOfLogicalProcessors,SocketDesignation,MaxClockSpeed,Manufacturer,L3CacheSize FROM Win32_Processor", o => new CpuInfo(o.S("Name"), (int)o.L("NumberOfCores"), (int)o.L("NumberOfLogicalProcessors"), o.S("SocketDesignation"), (int)o.L("MaxClockSpeed"), o.S("Manufacturer"), (int)o.L("L3CacheSize"))).FirstOrDefault() ?? h.Cpu;
        step?.Invoke(L.T("inventory.graphics_card"));
        var vram = VramByName();
        h.Gpus = Wmi.Try("SELECT Name,AdapterCompatibility,DriverVersion,DriverDate,AdapterRAM,PNPDeviceID FROM Win32_VideoController", o => new GpuInfo(o.S("Name"), GpuVendor(o.S("Name") + o.S("AdapterCompatibility")), o.S("DriverVersion"), o.Date("DriverDate"), vram.GetValueOrDefault(o.S("Name"), o.L("AdapterRAM")), o.S("PNPDeviceID"))).Where(g => g.PnpId.StartsWith("PCI", StringComparison.OrdinalIgnoreCase)).ToList();
        step?.Invoke(L.T("inventory.memory"));
        h.Ram = Wmi.Try("SELECT * FROM Win32_PhysicalMemory", o => new RamModule(o.S("DeviceLocator"), o.S("Manufacturer"), o.S("PartNumber"), o.L("Capacity"), (int)o.L("Speed"), (int)o.L("ConfiguredClockSpeed"), RamTypeName(o.L("SMBIOSMemoryType")), o.S("BankLabel"))).Select(r => r.Manufacturer.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? r with { Manufacturer = "" } : r).ToList(); if (h.Ram.Select(r => r.Slot).Distinct().Count() < h.Ram.Count) h.Ram = h.Ram.Select(r => r with { Slot = $"{r.Bank} {r.Slot}".Trim() }).ToList();
        h.RamBytes = h.Ram.Sum(r => r.Bytes);
        h.RamSlots = (int)Wmi.Try("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray", o => o.L("MemoryDevices")).Sum();
        step?.Invoke(L.T("inventory.motherboard_and_bios"));
        foreach (var b in Wmi.Try("SELECT Manufacturer,Product FROM Win32_BaseBoard", o => (o.S("Manufacturer"), o.S("Product")))) (h.BoardMaker, h.Board) = (Company(b.Item1), b.Item2);
        foreach (var b in Wmi.Try("SELECT Manufacturer,SMBIOSBIOSVersion,ReleaseDate FROM Win32_BIOS", o => (o.S("Manufacturer"), o.S("SMBIOSBIOSVersion"), o.Date("ReleaseDate")))) (h.BiosMaker, h.Bios, h.BiosDate) = b;
        foreach (var b in Wmi.Try("SELECT Manufacturer,Model FROM Win32_ComputerSystem", o => (o.S("Manufacturer"), o.S("Model")))) (h.PcMaker, h.PcModel) = (Company(b.Item1), b.Item2);
        step?.Invoke(L.T("inventory.storage"));
        h.Disks = Disks();
        step?.Invoke(L.T("inventory.monitors"));
        h.Monitors = Displays.Monitors();
        step?.Invoke(L.T("inventory.network_adapters"));
        h.Nets = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(n => n.NetworkInterfaceType is not (System.Net.NetworkInformation.NetworkInterfaceType.Loopback or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) && !System.Text.RegularExpressions.Regex.IsMatch(n.Description, @"-\d{4}$|WAN Miniport|Kernel Debug|Filter|QoS Packet"))
            .Select(n => new NetAdapter(n.Name, n.Description, BitConverter.ToString(n.GetPhysicalAddress().GetAddressBytes()).Replace('-', ':'), n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up, n.Speed, n.NetworkInterfaceType.ToString().Contains("Wireless") ? "Wi-Fi" : n.Description.Contains("Bluetooth") ? "Bluetooth" : "Ethernet")).ToList();
        step?.Invoke("Windows");
        using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
        {
            h.Build = Environment.OSVersion.Version.Build;
            var edition = k?.GetValue("EditionID") as string ?? "";
            h.Os = $"Windows {(h.Build >= 22000 ? "11" : "10")} {(edition.StartsWith("Professional") ? "Pro" : edition.StartsWith("Core") ? "Home" : edition)}";
            h.OsDisplay = k?.GetValue("DisplayVersion") as string ?? "";
            h.OsBuild = $"{h.Build}.{k?.GetValue("UBR")}";
            if (k?.GetValue("InstallDate") is int i) h.Installed = Db.Time(i);
        }
        h.IsLaptop = Battery.Present;
        return h;
    }
    public static List<DiskInfo> Disks() => Wmi.Try("SELECT * FROM MSFT_PhysicalDisk", o => new DiskInfo(int.TryParse(o.S("DeviceId"), out var i) ? i : -1, o.S("FriendlyName"), o.L("MediaType") switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => o.L("BusType") == 17 ? "SSD" : "" },
        o.L("BusType") switch { 7 => "USB", 8 => "RAID", 11 => "SATA", 17 => "NVMe", 10 => "SAS", 12 => "SD", var b => b.ToString() }, o.L("Size"), o.L("HealthStatus") switch { 0 => "ok", 1 => "warn", 2 => "bad", _ => "" }, o.S("SerialNumber"), o.S("FirmwareVersion")), @"root\Microsoft\Windows\Storage").OrderBy(d => d.Index).ToList();

    // AdapterRAM is a 32-bit field; the driver stores the real size as a QWORD in its class key.
    static Dictionary<string, long> VramByName()
    {
        var d = new Dictionary<string, long>();
        using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (var n in cls?.GetSubKeyNames() ?? Array.Empty<string>())
            try
            {
                using var k = cls!.OpenSubKey(n);
                if (k?.GetValue("DriverDesc") is string name && k.GetValue("HardwareInformation.qwMemorySize") is long v) d[name] = v;
            }
            catch (System.Security.SecurityException) { }
        return d;
    }
}
