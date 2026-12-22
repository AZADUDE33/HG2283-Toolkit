using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

// Instance, Path, Key and Location are private to a live UI session. They
// may contain serial numbers. Never use Number or a row index for opening.
internal sealed class DiskChoice
{
    internal string Name, Path, Instance, Location, Bus, Key;
    internal bool Blocked, Patriot, Rom, Miniport, Critical;
    internal int Number = -1;

    // UI abbreviation only. Resolve collisions before accepting a typed
    // alias, then use the full object and Recheck immediately before access.
    internal string Alias
    {
        get
        {
            if (String.IsNullOrEmpty(Key)) return "";
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Key.ToUpperInvariant())), 0, 4).Replace("-", "");
        }
    }
}

// Only Config Manager metadata. Discovery opens no device or volume handles.
internal static class DiskInventory
{
    const string DiskClass = "{4d36e967-e325-11ce-bfc1-08002be10318}";
    static readonly Guid DiskInterface = new Guid("53f56307-b6bf-11d0-94f2-00a0c91efb8b");
    static readonly Guid VolumeInterface = new Guid("53f5630d-b6bf-11d0-94f2-00a0c91efb8b");
    static readonly Guid StorageProperties = new Guid("4d1ebee8-0803-4774-9842-b77db50265e9");
    static readonly Guid RelationProperties = new Guid("4340a6c5-93fa-4706-972c-7b648008a5a7");
    static readonly Guid DateProperties = new Guid("83da6326-97a6-4088-9453-a1923f573b29");
    const uint PresentClass = 0x300, BufferSmall = 0x1a;
    const StringComparison Ordinal = StringComparison.OrdinalIgnoreCase;

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { internal Guid Group; internal uint Id; }

    static string Property(uint dev, uint id, byte[] buffer)
    {
        uint type, length = (uint)buffer.Length;
        uint code = CM_Get_DevNode_Registry_PropertyW(dev, id, out type, buffer, ref length, 0);
        if (code == BufferSmall && length > buffer.Length && length <= 65536)
        {
            buffer = new byte[length];
            code = CM_Get_DevNode_Registry_PropertyW(dev, id, out type, buffer, ref length, 0);
        }
        if (code != 0 || type != (id == 2 || id == 0x24 ? 7u : 1u) ||
            length < 2 || length > buffer.Length || (length & 1) != 0) return "";
        return Encoding.Unicode.GetString(buffer, 0, (int)length).TrimEnd('\0').Trim();
    }

    static string DevicePath(Guid deviceClass, string instance, char[] buffer)
    {
        if (CM_Get_Device_Interface_ListW(ref deviceClass, instance, buffer, (uint)buffer.Length, 0) != 0)
            return "";
        int end = Array.IndexOf(buffer, '\0');
        if (end < 5 || end + 1 >= buffer.Length || buffer[end + 1] != '\0') return "";
        string name = new string(buffer, 0, end);
        return name.StartsWith(@"\\?\", Ordinal) && name.EndsWith("#" + deviceClass.ToString("B"), Ordinal)
            ? name : "";
    }

    static long Arrival(uint dev, byte[] buffer)
    {
        var key = new PropertyKey { Group = DateProperties, Id = 102 };
        uint type, size = 8;
        return CM_Get_DevNode_PropertyW(dev, ref key, out type, buffer, ref size, 0) == 0 &&
            type == 16 && size == 8 ? BitConverter.ToInt64(buffer, 0) : 0;
    }

    // DEVPKEY_Storage_Disk_Number and _System_Critical are volume interface
    // properties. They can be absent on unpartitioned or virtual disks.
    // A number is just a hint for the picker, never a device identity.
    static void VolumeHints(DiskChoice disk, uint dev, byte[] buffer, char[] paths)
    {
        var key = new PropertyKey { Group = RelationProperties, Id = 5 }; // RemovalRelations
        uint type, size = (uint)buffer.Length;
        if (CM_Get_DevNode_PropertyW(dev, ref key, out type, buffer, ref size, 0) != 0 ||
            type != 0x2012 || size < 4 || size > buffer.Length || (size & 1) != 0) return;
        string relations = Encoding.Unicode.GetString(buffer, 0, (int)size);
        int number = -1;
        bool ambiguous = false;
        foreach (string id in relations.Split('\0'))
        {
            if (!id.StartsWith(@"STORAGE\Volume\", Ordinal)) continue;
            string path = DevicePath(VolumeInterface, id, paths);
            if (path.Length == 0) continue;
            key.Group = StorageProperties;
            key.Id = 5;
            size = 4;
            if (CM_Get_Device_Interface_PropertyW(path, ref key, out type, buffer, ref size, 0) == 0 &&
                type == 7 && size == 4)
            {
                int current = BitConverter.ToInt32(buffer, 0);
                if (current < 0 || (number >= 0 && number != current)) ambiguous = true;
                number = current;
            }
            key.Id = 4;
            size = 1;
            if (CM_Get_Device_Interface_PropertyW(path, ref key, out type, buffer, ref size, 0) == 0 &&
                type == 17 && size == 1 && buffer[0] != 0) disk.Critical = true;
        }
        if (!ambiguous) disk.Number = number;
    }

    static string Model(string friendly, string instance)
    {
        string result = friendly.Replace('\0', ' ').Trim();
        foreach (string suffix in new[] { " SCSI Disk Device", " USB Device", " ATA Device", " Disk Device" })
        {
            if (!result.EndsWith(suffix, Ordinal)) continue;
            result = result.Substring(0, result.Length - suffix.Length).TrimEnd();
            break;
        }
        if (result.StartsWith("NVMe ", Ordinal)) result = result.Substring(5).TrimStart();
        if (result.Length != 0) return result;
        // An instance suffix can contain a serial. Retain only the product field.
        int product = instance.IndexOf("&PROD_", Ordinal);
        if (product >= 0)
        {
            result = instance.Substring(product + 6).Split('&', '\\')[0].Replace('_', ' ').Trim();
            if (result.Length > 0) return result;
        }
        return "Накопитель";
    }

    internal static bool IsProtected(string text)
    {
        if (String.IsNullOrEmpty(text)) return false;
        // Include WD_BLACK, WD Black, WD-BLACK and padded SCSI product IDs.
        int pos = 0;
        const string token = "WDBLACK";
        foreach (char raw in text)
        {
            char c = Char.ToUpperInvariant(raw);
            if (c == '\0') { pos = 0; continue; }
            if (!Char.IsLetterOrDigit(c)) continue;
            pos = c == token[pos] ? pos + 1 : c == 'W' ? 1 : 0;
            if (pos == token.Length) return true;
        }
        return false;
    }

    static string BusHint(string id, string parent, string service, string location)
    {
        if (service.Equals("uaspstor", Ordinal)) return "USB UASP";
        if (parent.StartsWith(@"USB\", Ordinal) || id.StartsWith(@"USBSTOR\", Ordinal) ||
            service.Equals("USBSTOR", Ordinal) || location.IndexOf("#USB", Ordinal) >= 0) return "USB";
        if (service.Equals("stornvme", Ordinal) || service.Equals("nvme", Ordinal) ||
            id.StartsWith(@"SCSI\Disk&Ven_NVMe&", Ordinal)) return "NVMe";
        if (service.Equals("storahci", Ordinal) || location.IndexOf("#ATA(", Ordinal) >= 0) return "SATA";
        if (id.StartsWith(@"IDE\", Ordinal) || id.StartsWith(@"SCSI\Disk&Ven_ATA&", Ordinal)) return "ATA";
        if (id.StartsWith(@"SD\", Ordinal)) return "SD";
        if (id.StartsWith(@"SCSI\Disk&Ven_Msft&Prod_Virtual", Ordinal) ||
            parent.StartsWith(@"VMBUS\", Ordinal)) return "Virtual";
        if (id.StartsWith(@"SCSI\", Ordinal)) return "SCSI";
        return parent.StartsWith(@"PCI\", Ordinal) ? "PCIe" : "—";
    }

    static bool HasId(string ids, string first, string second)
    {
        foreach (string id in ids.Split('\0'))
            if (first.Equals(id, Ordinal) || second.Equals(id, Ordinal)) return true;
        return false;
    }

    // These flags route requests. PatriotPort still independently verifies
    // the PCI tree, driver, raw Identify and live session before service I/O.
    static void Classify(DiskChoice disk, string hardware, string parent, string driver, string service)
    {
        disk.Bus = BusHint(disk.Instance, parent, driver, disk.Location);
        disk.Blocked = IsProtected(disk.Instance) || IsProtected(hardware) || IsProtected(disk.Name);
        if (disk.Blocked || !service.Equals("disk", Ordinal) || disk.Bus != "NVMe" ||
            !disk.Location.StartsWith("PCIROOT(", Ordinal) || !disk.Location.Contains("#PCI(")) return;
        bool miniport = driver.Equals("nvme", Ordinal);
        if (!miniport && !driver.Equals("stornvme", Ordinal)) return;
        const string apf = @"PCI\VEN_1ED0&DEV_2283&SUBSYS_22831ED0&REV_";
        disk.Rom = parent.StartsWith(@"PCI\VEN_5A58&DEV_5913&SUBSYS_59135A58&REV_01\", Ordinal) &&
            disk.Instance.StartsWith(@"SCSI\Disk&Ven_NVMe&Prod_PCIe_SSD\", Ordinal) &&
            HasId(hardware, @"SCSI\DiskNVMe____PCIe_SSD________", @"SCSI\DiskNVMe____________________________________PCIe_SSD");
        disk.Patriot = disk.Rom || ((parent.StartsWith(apf + @"00\", Ordinal) ||
            parent.StartsWith(apf + @"01\", Ordinal)) &&
            disk.Instance.StartsWith(@"SCSI\Disk&Ven_NVMe&Prod_Patriot_M.2_P320\", Ordinal) &&
            HasId(hardware, @"SCSI\DiskNVMe____Patriot_M.2_P320", @"SCSI\DiskNVMe_____________________Patriot_M.2_P320_1024GB"));
        disk.Miniport = disk.Patriot && miniport;
    }

    static DiskChoice Inspect(string instance, byte[] workspace, char[] paths, bool hints)
    {
        uint dev, parent, status, problem;
        if (String.IsNullOrEmpty(instance) || CM_Locate_DevNodeW(out dev, instance, 0) != 0 ||
            CM_Get_DevNode_Status(out status, out problem, dev, 0) != 0 || (status & 8) == 0 ||
            problem != 0 || CM_Get_Parent(out parent, dev, 0) != 0) return null;
        string path = DevicePath(DiskInterface, instance, paths);
        if (path.Length == 0) return null;
        var parentId = new StringBuilder(512);
        if (CM_Get_Device_IDW(parent, parentId, (uint)parentId.Capacity, 0) != 0) return null;
        string controller = parentId.ToString();
        string driver = Property(parent, 5, workspace);
        string location = "";
        foreach (string candidate in Property(parent, 0x24, workspace).Split('\0'))
        {
            if (!candidate.StartsWith("PCIROOT(", Ordinal)) continue;
            if (location.Length > 0) { location = ""; break; }
            location = candidate.ToUpperInvariant();
        }
        string friendly = Property(dev, 13, workspace);
        string hardware = Property(dev, 2, workspace);
        var disk = new DiskChoice {
            Instance = instance, Path = path, Name = Model(friendly, instance), Location = location,
            Key = path + "|" + controller + "|" + driver + "|" + location + "|" +
                Arrival(dev, workspace).ToString("X16")
        };
        Classify(disk, hardware, controller, driver, Property(dev, 5, workspace));
        if (hints) VolumeHints(disk, dev, workspace, paths);
        return disk;
    }

    internal static DiskChoice[] List()
    {
        char[] ids = new char[2048];
        uint result = CM_Get_Device_ID_ListW(DiskClass, ids, (uint)ids.Length, PresentClass);
        for (int i = 0; result == BufferSmall && i < 3; i++)
        {
            uint size;
            if (CM_Get_Device_ID_List_SizeW(out size, DiskClass, PresentClass) != 0 ||
                size == 0 || size > 1048576) break;
            ids = new char[size];
            result = CM_Get_Device_ID_ListW(DiskClass, ids, size, PresentClass);
        }
        if (result != 0) throw new InvalidOperationException("Список устройств Windows недоступен. Обновите список.");
        var rows = new List<DiskChoice>();
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        byte[] workspace = new byte[4096];
        char[] paths = new char[1024];
        for (int start = 0; start < ids.Length && ids[start] != 0;)
        {
            int end = Array.IndexOf(ids, '\0', start);
            if (end < 0) break;
            var row = Inspect(new string(ids, start, end - start), workspace, paths, true);
            if (row != null && unique.Add(row.Path)) rows.Add(row);
            start = end + 1;
        }
        rows.Sort(delegate(DiskChoice x, DiskChoice y) {
            int left = x.Number < 0 ? Int32.MaxValue : x.Number;
            int right = y.Number < 0 ? Int32.MaxValue : y.Number;
            return left != right ? left.CompareTo(right) : String.Compare(x.Key, y.Key, Ordinal);
        });
        return rows.ToArray();
    }

    static bool Same(DiskChoice before, DiskChoice after)
    {
        return before != null && after != null && !before.Blocked && !after.Blocked &&
            !String.IsNullOrEmpty(before.Key) && String.Equals(before.Key, after.Key, Ordinal) &&
            before.Critical == after.Critical && before.Number == after.Number &&
            String.Equals(before.Path, after.Path, Ordinal) && String.Equals(before.Instance, after.Instance, Ordinal) &&
            before.Location == after.Location && before.Name == after.Name && before.Bus == after.Bus &&
            before.Patriot == after.Patriot && before.Rom == after.Rom && before.Miniport == after.Miniport;
    }

    internal static void Recheck(DiskChoice expected)
    {
        if (expected == null || expected.Blocked || IsProtected(expected.Name) || IsProtected(expected.Path))
            throw new InvalidOperationException("Доступ к выбранному накопителю запрещён.");
        if (!Same(expected, Inspect(expected.Instance, new byte[4096], new char[1024], true)))
            throw new InvalidOperationException("Устройство изменилось. Обновите список и выберите диск заново.");
    }

    internal static void SelfTest()
    {
        const string model = @"SCSI\Disk&Ven_NVMe&Prod_Patriot_M.2_P320\demo";
        const string apf = @"PCI\VEN_1ED0&DEV_2283&SUBSYS_22831ED0&REV_00\demo";
        const string hardware = @"SCSI\DiskNVMe____Patriot_M.2_P320";
        const string root = "PCIROOT(0)#PCI(0000)";
        var d = new DiskChoice { Instance = model, Name = Model("", model), Location = root, Key = "first" };
        Classify(d, hardware, apf, "stornvme", "disk");
        var old = new DiskChoice { Instance = model, Name = d.Name, Location = root, Key = "second" };
        Classify(old, hardware, apf, "stornvme", "disk");
        if (!d.Patriot || d.Rom || d.Miniport || d.Blocked || !Same(d, d) || Same(d, old) ||
            d.Alias.Length != 8 || d.Alias == old.Alias ||
            !IsProtected("WD_BLACK") || !IsProtected("NVMe WD-Black") || !IsProtected("WDBLACK") ||
            IsProtected("example SSD") || BusHint(model, apf, "UASPStor", "") != "USB UASP")
            throw new InvalidOperationException("Disk inventory self-test failed.");
        var fake = new DiskChoice { Instance = model, Name = d.Name, Location = root, Key = d.Key };
        Classify(fake, hardware, @"USB\VID_0000", "USBSTOR", "disk");
        if (fake.Patriot || fake.Bus != "USB" || Same(d, fake))
            throw new InvalidOperationException("Non-PCI routing error.");
        var blocked = new DiskChoice { Instance = model, Name = "WD Black", Location = root, Key = d.Key };
        Classify(blocked, hardware, apf, "nvme", "disk");
        if (!blocked.Blocked || blocked.Patriot || Same(blocked, blocked))
            throw new InvalidOperationException("Protected disk self-test failed.");
        const string service = @"PCI\VEN_5A58&DEV_5913&SUBSYS_59135A58&REV_01\demo";
        var rom = new DiskChoice { Instance = @"SCSI\Disk&Ven_NVMe&Prod_PCIe_SSD\demo",
            Name = "PCIe SSD", Location = root, Key = "rom" };
        Classify(rom, @"SCSI\DiskNVMe____PCIe_SSD________", service, "nvme", "disk");
        var wrong = new DiskChoice { Instance = rom.Instance, Name = rom.Name, Location = root, Key = rom.Key };
        Classify(wrong, hardware, service, "nvme", "disk");
        if (!rom.Patriot || !rom.Rom || !rom.Miniport || wrong.Patriot || wrong.Rom || Same(rom, wrong))
            throw new InvalidOperationException("ROM routing self-test failed.");
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Get_Device_ID_List_SizeW(out uint size, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] ids, uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Locate_DevNodeW(out uint dev, string instance, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Get_Device_IDW(uint dev, StringBuilder value, uint size, uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern uint CM_Get_Parent(out uint parent, uint dev, uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint dev, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Get_Device_Interface_ListW(ref Guid guid, string instance, [Out] char[] paths, uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Get_DevNode_Registry_PropertyW(uint dev, uint id, out uint kind, [Out] byte[] buffer, ref uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Get_DevNode_PropertyW(uint dev, ref PropertyKey key, out uint type, [Out] byte[] data, ref uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Get_Device_Interface_PropertyW(string path, ref PropertyKey key, out uint type, [Out] byte[] data, ref uint size, uint flags);
}
