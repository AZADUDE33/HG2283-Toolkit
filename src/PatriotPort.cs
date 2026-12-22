// Direct M.2 transport for the 1 TB HG2283 P320. No physical drive scan,
// file export or automatic retries. Factory commands require a separate callback.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

public static class PatriotPort
{
    private const string RomId = @"PCI\VEN_5A58&DEV_5913&SUBSYS_59135A58&REV_01\";
    private const string ApfId = @"PCI\VEN_1ED0&DEV_2283&SUBSYS_22831ED0&REV_";
    private const string Model = "Patriot M.2 P320 1024GB";
    private const string PhisonSha = "59FD152B8954AD59A52DE684F9061FB907D6E5463D7CD6229CA7EC838810A989";
    // Identify Controller excluding bytes [4,24), the serial number.
    private const string RomSha = "1A951161EDE23156D40D90626482CBD4BCDFC2A3672584628E6FCEF8014F8E41";
    private static readonly Guid StoragePort = new Guid("2accfe60-c130-11d2-b082-00a0c91efb8b");
    private static readonly Guid Disk = new Guid("53f56307-b6bf-11d0-94f2-00a0c91efb8b");
    private static readonly object Gate = new object();
    private static string proof, recoveryProof;
    private static bool inRecovery;

    private sealed class Target
    {
        internal bool Rom, Miniport;
        internal string DiskPath, PortPath, Slot;
        internal string Key { get { return Slot + "|" + DiskPath + "|" + PortPath; } }
    }

    /// <summary>Checks present PCI nodes only. No disk or storage port is opened.</summary>
    public static string Detect()
    {
        Target t = Find();
        return t == null ? "" : (t.Rom ? "ROM" : "APF");
    }

    /// <summary>Physical PCI location, stable across APF to ROM transitions.</summary>
    public static string Location()
    {
        Target t = Find();
        Require(t != null, "No supported HG2283 device on direct PCIe.");
        return t.Slot;
    }

    /// <summary>
    /// Read(false) returns Identify and, in normal mode, namespace, SMART and slot log.
    /// Only after explicit user confirmation of the ROM target, call Read(true)
    /// in this same process for one D0 + D2/90 pair. D0 may change device state.
    /// The returned buffers contain identifiers and should never be published raw.
    /// </summary>
    internal static void ForgetSelection()
    {
        lock (Gate) { proof = recoveryProof = null; }
    }

    internal static Dictionary<string, byte[]> ReadSelected(bool flash, DiskChoice choice)
    {
        lock (Gate)
        {
            Require(!inRecovery, "A recovery session is already running.");
            string previous = proof;
            proof = null; // consume even on error
            recoveryProof = null;
            Target t = Find();
            Require(t != null, "No supported HG2283 device on direct PCIe.");
            Require(choice != null && choice.Patriot && !choice.Blocked &&
                    Same(t.DiskPath, choice.Path) && Same(t.Slot, choice.Location) &&
                    t.Miniport == choice.Miniport && t.Rom == choice.Rom &&
                    (!t.Rom || !choice.Critical),
                    "Выбранный диск и контроллер HG2283 не совпали.");
            DiskInventory.Recheck(choice);
            if (flash)
            {
                Require(t.Rom && t.Miniport, "Flash ID requires HG2283 ROM and the verified Phison driver.");
                Require(previous != null, "Read ROM Identify first in this same application session.");
            }
            if (t.Miniport) CheckDriver();
            var result = new Dictionary<string, byte[]>();
            // Phison's miniport requires read/write access even for Identify.
            using (SafeFileHandle handle = t.Miniport ? Open(t.PortPath, 0xc0000000) : Open(t.DiskPath, 0))
            {
                byte[] ctrl = Standard(t, handle, Page.Controller);
                CheckIdentity(ctrl, t.Rom);
                result.Add("controller", ctrl);
                if (!t.Rom)
                {
                    result.Add("ns", Standard(t, handle, Page.Namespace));
                    result.Add("smart", Standard(t, handle, Page.Smart));
                    result.Add("slot", Standard(t, handle, Page.Slot));
                    Recheck(t);
                }
                else if (t.Miniport)
                {
                    Recheck(t);
                    string current = t.Key + "|" + Hash(ctrl);
                    if (flash)
                    {
                        Require(current == previous, "ROM device changed. Read Identify again.");
                        result.Add("fid", Flash(t, handle));
                        recoveryProof = current;
                    }
                    else proof = current;
                }
            }
            return result;
        }
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static string Hash(byte[] data)
    {
        using (SHA256 sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
    }

    private static void CheckDriver()
    {
        string path = Path.Combine(Environment.SystemDirectory, @"drivers\nvme.sys");
        using (RegistryKey service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\nvme"))
        {
            string image = service == null ? null : service.GetValue("ImagePath") as string;
            Require(Same(image, @"\SystemRoot\System32\drivers\nvme.sys") ||
                    Same(image, @"System32\drivers\nvme.sys") || Same(image, path) || Same(image, @"\??\" + path),
                    "Unrecognized nvme service image path. No commands sent.");
        }
        Require(Hash(File.ReadAllBytes(path)) == PhisonSha,
                "Unsupported nvme.sys build. The direct miniport requires the verified Phison 1.5.0.0 binary.");
    }

    private static void CheckIdentity(byte[] ctrl, bool rom)
    {
        Require(ctrl.Length == 4096, "Truncated Identify Controller data.");
        string model = Encoding.ASCII.GetString(ctrl, 24, 40).Trim(' ', '\0');
        string fw = Encoding.ASCII.GetString(ctrl, 64, 8);
        if (!rom)
        {
            Require(U32(ctrl, 0) == 0x1ed01ed0 && model == Model && fw.StartsWith("APF", StringComparison.Ordinal),
                    "Controller identity does not match a supported Patriot P320.");
            return;
        }
        byte[] stable = new byte[4076];
        Buffer.BlockCopy(ctrl, 0, stable, 0, 4);
        Buffer.BlockCopy(ctrl, 24, stable, 4, 4072);
        Require(U32(ctrl, 0) == 0x5a585a58 && model == "PCIe SSD" && fw == "APR1M1R0" &&
                (ctrl[264] & 1) != 0 && Hash(stable) == RomSha, "Unknown HG2283 ROM fingerprint.");
        bool letter = false;
        for (int i = 4; i < 24; i++)
        {
            if (ctrl[i] >= 'A' && ctrl[i] <= 'Z') letter = true;
            else Require(ctrl[i] >= '0' && ctrl[i] <= '9', "Unexpected ROM serial format.");
        }
        Require(letter, "Invalid ROM serial format.");
    }

    private static bool Same(string a, string b)
    {
        return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Starts(string id, string prefix)
    {
        return id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static void Cm(uint rc)
    {
        Require(rc == 0, "Windows PnP lookup failed (CONFIGRET 0x" + rc.ToString("X") + ").");
    }

    private static void Started(uint dev)
    {
        uint flags, problem;
        Cm(CM_Get_DevNode_Status(out flags, out problem, dev, 0));
        Require((flags & 8) != 0 && problem == 0, "The selected device has not started in Windows.");
    }

    private static string Property(uint dev, uint property)
    {
        uint type, length = 1024;
        byte[] buf = new byte[length];
        Cm(CM_Get_DevNode_Registry_PropertyW(dev, property, out type, buf, ref length, 0));
        bool multi = property == 2 || property == 0x24; // Hardware IDs and location paths
        Require(type == (multi ? 7 : 1) && length >= 2 && length <= buf.Length &&
                (length & 1) == 0, "Invalid PnP property.");
        return Encoding.Unicode.GetString(buf, 0, (int)length).TrimEnd('\0').Trim();
    }

    private static bool MatchesDisk(string instance, bool rom, string hardwareIds)
    {
        string prefix = rom ? @"SCSI\DISK&VEN_NVME&PROD_PCIE_SSD\" : @"SCSI\DISK&VEN_NVME&PROD_PATRIOT_M.2_P320\";
        if (!Starts(instance, prefix) || instance.Length == prefix.Length) return false;
        // Windows can localize the display name and the "SCSI Disk Device"
        // suffix. Match the invariant NVMe hardware IDs, then check Identify.
        foreach (string id in hardwareIds.Split('\0'))
        {
            if (rom && (Same(id, @"SCSI\DiskNVMe____PCIe_SSD________") ||
                        Same(id, @"SCSI\DiskNVMe____________________________________PCIe_SSD"))) return true;
            if (!rom && (Same(id, @"SCSI\DiskNVMe____Patriot_M.2_P320") ||
                         Same(id, @"SCSI\DiskNVMe_____________________Patriot_M.2_P320_1024GB"))) return true;
        }
        return false;
    }

    private static string Interface(Guid guid, string id)
    {
        char[] paths = new char[4096];
        Cm(CM_Get_Device_Interface_ListW(ref guid, id, paths, (uint)paths.Length, 0));
        string[] present = new string(paths).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
        string expected = @"\\?\" + id.Replace('\\', '#') + "#" + guid.ToString("B");
        Require(present.Length == 1 && Same(present[0], expected), "No unique matching storage interface.");
        return present[0];
    }

    private static Target Find()
    {
        // CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT
        const uint flags = 0x101;
        uint length;
        Cm(CM_Get_Device_ID_List_SizeW(out length, "PCI", flags));
        Require(length > 0 && length <= 4194304, "Unexpected PCI list size.");
        char[] buffer = new char[length];
        Cm(CM_Get_Device_ID_ListW("PCI", buffer, length, flags));
        string pci = null;
        foreach (string id in new string(buffer).Split('\0'))
        {
            if (!Starts(id, RomId) && !Starts(id, ApfId + @"00\") && !Starts(id, ApfId + @"01\")) continue;
            Require(pci == null, "Multiple matching controllers. Disconnect extra HG2283 devices first.");
            pci = id;
        }
        if (pci == null) return null;
        uint parent, child, actualParent, other;
        Cm(CM_Locate_DevNodeW(out parent, pci, 0));
        Started(parent);
        Cm(CM_Get_Child(out child, parent, 0));
        Cm(CM_Get_Parent(out actualParent, child, 0));
        Require(parent == actualParent && CM_Get_Sibling(out other, child, 0) == 13,
                "Expected exactly one disk attached to the selected controller.");
        Started(child);
        var instance = new StringBuilder(512);
        Cm(CM_Get_Device_IDW(child, instance, (uint)instance.Capacity, 0));
        string idDisk = instance.ToString();
        bool rom = Starts(pci, RomId);
        Require(Same(Property(child, 5), "disk") && MatchesDisk(idDisk, rom, Property(child, 2)),
                "Disk identity does not match its PCI controller.");
        string driver = Property(parent, 5);
        bool mini = Same(driver, "nvme");
        Require(mini || Same(driver, "stornvme"), "Unsupported NVMe driver.");
        string slot = null;
        foreach (string path in Property(parent, 0x24).Split('\0')) // CM_DRP_LOCATION_PATHS
        {
            if (!Starts(path, "PCIROOT(")) continue;
            Require(slot == null, "Ambiguous PCI location.");
            slot = path.ToUpperInvariant();
        }
        Require(slot != null && slot.Contains("#PCI("), "Cannot verify physical PCI location.");
        return new Target {
            Rom = rom, Miniport = mini, Slot = slot, DiskPath = Interface(Disk, idDisk),
            PortPath = mini ? Interface(StoragePort, pci) : pci
        };
    }

    private static void Recheck(Target expected)
    {
        Target now = Find();
        Require(now != null && now.Key == expected.Key && now.Rom == expected.Rom &&
                now.Miniport == expected.Miniport, "Device or driver changed during inspection.");
    }

    private static SafeFileHandle Open(string path, uint access, uint share = 3)
    {
        SafeFileHandle file = CreateFileW(path, access, share, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (file.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            file.Dispose();
            throw new Win32Exception(error, error == 5 ? "Device access denied. Run as administrator." :
                                     "Could not open the verified device (Windows " + error + ").");
        }
        return file;
    }

    private static uint U32(byte[] data, int offset) { return BitConverter.ToUInt32(data, offset); }
    private static void Put(byte[] data, int offset, uint value)
    {
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, data, offset, 4);
    }

    private static int NativeIo(SafeFileHandle file, uint code, byte[] request, byte[] response, string name)
    {
        int used;
        if (!DeviceIoControl(file, code, request, request == null ? 0 : request.Length,
                             response, response.Length, out used, IntPtr.Zero))
        {
            int error = Marshal.GetLastWin32Error();
            throw new Win32Exception(error, name + " failed (Windows " + error + ").");
        }
        Require(used >= 0 && used <= response.Length, name + " returned an invalid byte count.");
        return used;
    }

    private static void Io(SafeFileHandle file, uint code, byte[] request, byte[] response, string name)
    {
        Require(NativeIo(file, code, request, response, name) == response.Length,
                name + " returned an unexpected length.");
    }

    private enum Page { Controller, Namespace, Smart, Slot, Setup, FlashId }

    private static byte[] Standard(Target t, SafeFileHandle file, Page page)
    {
        Require(page >= Page.Controller && page <= Page.Slot, "Unsupported diagnostic page.");
        Recheck(t);
        if (t.Miniport) return Mini(file, page);
        // IOCTL_STORAGE_QUERY_PROPERTY / STORAGE_PROTOCOL_SPECIFIC_DATA
        bool identify = page == Page.Controller || page == Page.Namespace;
        uint kind = identify ? 1u : 2u;
        int count = identify ? 4096 : 512;
        byte[] query = new byte[48 + count];
        Put(query, 0, page == Page.Controller || page == Page.Smart ? 49u : 50u);
        Put(query, 8, 3);
        Put(query, 12, kind);
        Put(query, 16, page == Page.Controller ? 1u : page == Page.Namespace ? 0u : page == Page.Smart ? 2u : 3u);
        Put(query, 24, 40);
        Put(query, 28, (uint)count);
        if (page == Page.Slot) Put(query, 44, 1);
        byte[] reply = new byte[query.Length];
        Io(file, 0x2d1400, query, reply, page.ToString());
        Require(U32(reply, 0) == 48 && U32(reply, 4) == 48 && U32(reply, 8) == 3 &&
                U32(reply, 12) == kind && U32(reply, 24) == 40 && U32(reply, 28) == count,
                "Malformed NVMe protocol descriptor for " + page + ".");
        return Slice(reply, 48, count);
    }

    private static byte[] Slice(byte[] source, int offset, int count)
    {
        byte[] data = new byte[count];
        Buffer.BlockCopy(source, offset, data, 0, count);
        return data;
    }

    private static byte[] Packet(Page page)
    {
        int count = page == Page.Setup ? 0 : page == Page.Controller || page == Page.Namespace ? 4096 : 512;
        byte[] buf = new byte[153 + count];
        Put(buf, 0, 28);
        Encoding.ASCII.GetBytes("NvmeMini").CopyTo(buf, 4);
        Put(buf, 12, 10);
        Put(buf, 16, 0xe0002000);
        Put(buf, 24, (uint)(125 + count));
        const int sqe = 52;
        switch (page)
        {
            case Page.Controller:
                buf[sqe] = 6; buf[sqe + 40] = 1; break;
            case Page.Namespace:
                buf[sqe] = 6; buf[sqe + 4] = 1; break;
            case Page.Smart:
            case Page.Slot:
                buf[sqe] = 2;
                Put(buf, sqe + 4, uint.MaxValue);
                Put(buf, sqe + 40, page == Page.Smart ? 0x7f0002u : 0x7f0003u);
                break;
            case Page.Setup:
                buf[sqe] = 0xd0;
                Put(buf, sqe + 52, 0x48464353);
                Put(buf, sqe + 60, 0xd3f60000);
                break;
            case Page.FlashId:
                buf[sqe] = 0xd2;
                buf[sqe + 40] = 0x80;
                buf[sqe + 48] = 0x90;
                Put(buf, sqe + 60, 0xd4f70000);
                break;
            default: throw new InvalidOperationException("Unsupported page.");
        }
        Put(buf, 132, count == 0 ? 0u : 2u);
        Put(buf, 148, (uint)buf.Length);
        return buf;
    }

    private static byte[] Mini(SafeFileHandle port, Page page)
    {
        byte[] buf = Packet(page);
        Io(port, 0x4d008, buf, buf, page.ToString());
        return ParseMini(buf, page);
    }

    private static byte[] ParseMini(byte[] buf, Page page)
    {
        Require(buf.Length == Packet(page).Length, "Malformed miniport response length.");
        CheckCompletion(buf, page.ToString());
        return Slice(buf, 152, buf.Length - 153);
    }

    private static void CheckCompletion(byte[] buf, string page)
    {
        Require(buf.Length >= 153 && U32(buf, 0) == 28 && Encoding.ASCII.GetString(buf, 4, 8) == "NvmeMini",
                "Malformed miniport response.");
        uint srb = U32(buf, 20);
        ushort status = BitConverter.ToUInt16(buf, 130);
        int sc = (status >> 1) & 255, sct = (status >> 9) & 7;
        bool empty = BitConverter.ToUInt64(buf, 116) == 0 && BitConverter.ToUInt64(buf, 124) == 0;
        Require(!empty && srb == 0 && BitConverter.ToUInt16(buf, 126) == 0 && sc == 0 && sct == 0 &&
                (status & 0x8000) == 0,
                page + " failed (SRB " + srb + ", NVMe SCT " + sct + ", SC " + sc +
                (empty ? ", missing completion" : "") + ").");
    }

    private static void GuardRomDisk(SafeFileHandle disk)
    {
        // Fail closed on any partition, normal-sized disk or unreadable layout.
        // This excludes Windows boot and system volumes without opening them.
        byte[] size = new byte[8];
        Io(disk, 0x7405c, null, size, "ROM size");
        Require(BitConverter.ToInt64(size, 0) == 1048576, "Expected a 1 MiB ROM disk.");
        byte[] layout = new byte[4096];
        int used = NativeIo(disk, 0x70050, null, layout, "ROM partition guard");
        Require(used >= 48 && (U32(layout, 0) == 0 || U32(layout, 0) == 2) && U32(layout, 4) == 0,
                "An unpartitioned ROM device is required.");
    }

    private static byte[] Flash(Target t, SafeFileHandle port)
    {
        Require(t.Miniport && t.Rom, "ROM miniport required.");
        Recheck(t);
        using (SafeFileHandle disk = Open(t.DiskPath, 0x80000000))
        {
            GuardRomDisk(disk);
            CheckDriver();
            Recheck(t);
            Mini(port, Page.Setup);
            byte[] ids = Mini(port, Page.FlashId);
            for (int i = 0; i < 32; i++)
                if (ids[i * 8] != 0 && ids[i * 8] != 255) return ids;
            throw new InvalidOperationException("The ROM returned no populated Flash ID banks.");
        }
    }

    /// <summary>
    /// One synchronous recovery callback. The caller must already have qualified
    /// the board, checked the APF backup and received the user's authorization.
    /// The delegate accepts only unmodified frames produced by FactoryPackets.
    /// </summary>
    public static void WithRom(string expectedLocation, Action<Func<byte[], byte[]>> action)
    {
        if (action == null) throw new ArgumentNullException("action");
        lock (Gate)
        {
            Require(!inRecovery && recoveryProof != null,
                    "Run ROM Identify and Flash ID in this session before recovery.");
            string expected = recoveryProof;
            proof = recoveryProof = null;
            Target t = Find();
            Require(t != null && t.Rom && t.Miniport && t.Slot == expectedLocation,
                    "The ROM device, driver or physical PCI slot changed.");
            CheckDriver();
            // Keep this specific disk open exclusively and use a single matching
            // controller handle for every command, including the final Identify.
            using (SafeFileHandle disk = Open(t.DiskPath, 0x80000000, 0))
            using (SafeFileHandle port = Open(t.PortPath, 0xc0000000))
            {
                Recheck(t);
                GuardRomDisk(disk);
                CheckAdapter(port);
                byte[] ctrl = Standard(t, port, Page.Controller);
                CheckIdentity(ctrl, true);
                Require(expected == t.Key + "|" + Hash(ctrl), "ROM session identity changed.");
                CheckDriver();
                Recheck(t);
                var session = new Session(t, port);
                inRecovery = true;
                try
                {
                    action(session.Send);
                    Require(session.Valid, "Recovery callback ended with an incomplete or failed command.");
                }
                finally
                {
                    session.Close();
                    inRecovery = false;
                }
            }
        }
    }

    private static void CheckAdapter(SafeFileHandle port)
    {
        byte[] query = new byte[12], reply = new byte[4096];
        Put(query, 0, 1); // StorageAdapterProperty
        int n = NativeIo(port, 0x2d1400, query, reply, "Storage adapter limits");
        Require(n == 32 && U32(reply, 8) == 131072 && reply[24] == 17 &&
                Hash(Slice(reply, 0, n)) == "18BF48B4F72C4F6686CE3326AD758FC78F0AF977F9778CC544C227055F978289",
                "Requires the qualified Phison adapter with 128 KiB transfer limit.");
    }

    private static byte[] VerifiedCopy(byte[] packet)
    {
        Require(packet != null && packet.Length >= 153 && packet.Length <= 65536 + 153,
                "Invalid factory packet size.");
        byte[] copy = (byte[])packet.Clone();
        Require(FactoryPackets.IsOriginal(packet, copy), "Unknown or modified factory packet.");
        uint direction = U32(copy, 132), seconds = U32(copy, 12);
        int n = copy.Length - 153;
        Require(direction <= 2 && copy[52] == 0xd0 + direction && U32(copy, 92) == n / 4 &&
                U32(copy, 140) == (direction == 1 ? copy.Length : 0) && U32(copy, 148) == copy.Length &&
                U32(copy, 24) == copy.Length - 28 && U32(copy, 16) == 0xe0002000 &&
                (seconds == 10 || seconds == 60 || (seconds == 180 && direction == 1)) &&
                (direction == 0) == (n == 0), "Unsupported service transfer.");
        return copy;
    }

    private sealed class Session
    {
        private readonly Target target;
        private readonly SafeFileHandle port;
        private readonly int thread = System.Threading.Thread.CurrentThread.ManagedThreadId;
        private int lastHead = -1, lastCid = -1, headLimit, cidLimit;
        private bool prepared, open = true;

        internal Session(Target device, SafeFileHandle handle) { target = device; port = handle; }
        internal bool Valid { get { return open && !prepared; } }
        internal void Close() { open = false; }

        // This driver increments SQHD and CID independently. A gap can indicate
        // an intervening command or a reset. Both counters can wrap normally.
        private static void Advance(ref int previous, ref int limit, int current)
        {
            int next = previous + 1;
            if (current == 0 && limit == 0 && next >= 128 && next <= 4096 && (next & (next - 1)) == 0)
                limit = next;
            Require(previous < 0 || current == (limit == 0 ? next : next % limit),
                    "NVMe admin queue changed unexpectedly. Recovery stopped.");
            previous = current;
        }

        internal byte[] Send(byte[] packet)
        {
            Require(thread == System.Threading.Thread.CurrentThread.ManagedThreadId && open,
                    "The factory session is closed or belongs to another thread.");
            open = false; // any exception invalidates this delegate
            byte[] frame = VerifiedCopy(packet);
            bool prepare = frame[52] == 0xd0 && U32(frame, 100) == 0 && U32(frame, 104) == 0x48464353;
            Require(prepare != prepared, "Expected a single preparation before each service command.");
            Recheck(target);
            int direction = frame[132];
            int used = NativeIo(port, 0x4d008, frame, frame, "Factory request");
            // The Phison miniport returns only the header for host-to-controller transfers.
            Require(used == (direction == 1 ? 153 : frame.Length), "Short factory completion.");
            CheckCompletion(frame, "Factory request");
            Advance(ref lastHead, ref headLimit, BitConverter.ToUInt16(frame, 124));
            Advance(ref lastCid, ref cidLimit, BitConverter.ToUInt16(frame, 128));
            prepared = prepare;
            open = true;
            return direction == 2 ? Slice(frame, 152, frame.Length - 153) : new byte[0];
        }
    }

    /// <summary>Offline only. No Windows device discovery or I/O.</summary>
    public static void SelfTest()
    {
        const string disk = @"SCSI\Disk&Ven_NVMe&Prod_Patriot_M.2_P320\sample";
        const string names = "GenDisk\0SCSI\\DiskNVMe____Patriot_M.2_P320\0";
        Require(MatchesDisk(disk, false, names) && !MatchesDisk(disk, true, names) &&
                !MatchesDisk(disk, false, "GenDisk") && !MatchesDisk(disk.Replace("P320", "P320X"), false, names),
                "PnP model check failed.");
        byte[] ctrl = Packet(Page.Controller), setup = Packet(Page.Setup), fid = Packet(Page.FlashId);
        byte[] capture = new byte[ctrl.Length + setup.Length + fid.Length];
        ctrl.CopyTo(capture, 0);
        setup.CopyTo(capture, ctrl.Length);
        fid.CopyTo(capture, ctrl.Length + setup.Length);
        Require(Hash(capture) == "0A639569BEFAFF143E456503577E42659291FF066EDA9D85137A8641D2E477E7",
                "ROM request reference mismatch.");
        byte[] original = FactoryPackets.Prepare(true);
        byte[] copy = VerifiedCopy(original);
        Require(Hash(copy) == Hash(setup) && !FactoryPackets.IsOriginal(copy, original),
                "Factory packet origin check failed.");
        copy[52] ^= 1;
        Require(!FactoryPackets.IsOriginal(original, copy), "Modified packet accepted.");
        fid[130] = 1;
        Require(ParseMini(fid, Page.FlashId).Length == 512, "Flash ID response parser failed.");
        foreach (int offset in new[] { 20, 126, 130, 131 })
        {
            byte[] invalid = (byte[])fid.Clone();
            invalid[offset] ^= 2;
            try { ParseMini(invalid, Page.FlashId); }
            catch (InvalidOperationException) { continue; }
            throw new InvalidOperationException("Invalid NVMe completion accepted.");
        }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint size, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] list, uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(out uint dev, string id, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint dev, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Child(out uint child, uint dev, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Parent(out uint parent, uint dev, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Sibling(out uint sibling, uint dev, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_IDW(uint dev, StringBuilder id, uint length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_Registry_PropertyW(uint dev, uint property, out uint type,
        [Out] byte[] data, ref uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(ref Guid guid, string id, [Out] char[] list,
        uint size, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, [In] byte[] request, int inSize,
        [Out] byte[] reply, int outSize, out int used, IntPtr overlapped);
}
