using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

// One snapshot. Missing data stays missing. Never equate an unsupported
// prediction query with a drive reporting that no failure is predicted.
internal sealed class DiskReport
{
    internal string Model = "", Bus = "", Firmware = "", Note = "";
    internal int Number = -1, LogicalSectorSize;
    internal ulong Bytes;
    internal int? Temperature;
    internal bool? PredictFailure, SeekPenalty, Trim;
    internal Dictionary<string, byte[]> Pages = new Dictionary<string, byte[]>();
}

// Only FILE_ANY_ACCESS metadata requests, on the selected disk interface.
// No PhysicalDrive number lookup, controller handle, WMI scan or pass-through.
// Windows SDK winioctl.h, ntddstor.h and ntdddisk.h
// https://learn.microsoft.com/en-us/windows/win32/fileio/working-with-nvme-devices
internal static class DiskReader
{
    private const uint Number = 0x2d1080, Geometry = 0x700a0, Property = 0x2d1400,
                       Predict = 0x2d1100, FirmwareInfo = 0x2d1c00;
    private const string Suffix = @"#{53f56307-b6bf-11d0-94f2-00a0c91efb8b}";
    private static readonly string[] BusNames = { "", "SCSI", "ATAPI", "ATA", "1394", "SSA",
        "FC", "USB", "RAID", "iSCSI", "SAS", "SATA", "SD", "MMC", "Virtual",
        "VHD", "Spaces", "NVMe", "SCM", "UFS", "NVMe-oF" };
    private static readonly byte[] Empty = new byte[0];
    private delegate byte[] Query(uint code, byte[] input, int size);

    internal static DiskReport Read(DiskChoice disk)
    {
        if (disk == null || disk.Blocked || disk.Rom || String.IsNullOrEmpty(disk.Key) ||
            String.IsNullOrEmpty(disk.Path) || !disk.Path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            !disk.Path.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Выберите доступный диск в обычном режиме.");
        DiskInventory.Recheck(disk);
        // Desired access 0, FILE_SHARE_READ | FILE_SHARE_WRITE, OPEN_EXISTING.
        using (var handle = CreateFileW(disk.Path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            DiskReport report = Collect(disk.Name, disk.Bus, delegate(uint code, byte[] input, int size)
            {
                int used;
                byte[] output = new byte[size];
                if (!DeviceIoControl(handle, code, input, input == null ? 0 : input.Length,
                                     output, output.Length, out used, IntPtr.Zero))
                {
                    int error = Marshal.GetLastWin32Error();
                    // Unsupported, unavailable or denied optional properties are common
                    // behind USB bridges. Do not retry or send a different protocol.
                    switch (error)
                    {
                        case 1: case 5: case 22: case 24: case 50: case 87:
                        case 120: case 122: case 234: case 1168: return Empty;
                        default: throw new Win32Exception(error);
                    }
                }
                if (used < 0 || used > size) throw new InvalidDataException("Ошибочный размер ответа Windows.");
                if (code == Number && disk.Number >= 0 && used == 12 && Word(output, 4) != (uint)disk.Number)
                    throw new InvalidDataException("Номер устройства изменился. Обновите список дисков.");
                if (used != size) Array.Resize(ref output, used);
                return output;
            });
            DiskInventory.Recheck(disk);
            return report;
        }
    }

    private static uint Word(byte[] b, int at) { return BitConverter.ToUInt32(b, at); }
    private static void Put(byte[] b, int at, uint n) { BitConverter.GetBytes(n).CopyTo(b, at); }
    private static byte[] Request(uint property)
    {
        var q = new byte[12]; // STORAGE_PROPERTY_QUERY, PropertyStandardQuery
        Put(q, 0, property);
        return q;
    }

    private static bool Header(byte[] data, uint minVersion, int minSize)
    {
        return data.Length >= minSize && Word(data, 0) >= minVersion &&
            Word(data, 0) <= Word(data, 4) && Word(data, 4) >= minSize && Word(data, 4) <= data.Length;
    }

    private static string Ascii(byte[] data, int start, int count)
    {
        int end = start + count;
        while (end > start && (data[end - 1] == 0 || data[end - 1] == 32)) --end;
        for (int i = start; i < end; ++i) if (data[i] < 32 || data[i] > 126) return "";
        return Encoding.ASCII.GetString(data, start, end - start).TrimStart();
    }

    private static string Field(byte[] descriptor, int position)
    {
        uint offset = Word(descriptor, position), limit = Word(descriptor, 4);
        if (offset < 36 || offset >= limit) return "";
        // Never output the serial field, including aliased or overlapping offsets.
        uint serial = Word(descriptor, 24);
        if (serial >= 36 && serial < limit)
        {
            if (serial <= offset)
            {
                if (Array.IndexOf(descriptor, (byte)0, (int)serial, (int)(offset - serial)) < 0) return "";
            }
            else limit = serial;
        }
        int start = (int)offset;
        int end = Array.IndexOf(descriptor, (byte)0, start, (int)limit - start);
        return end < 0 || end - start > 128 ? "" : Ascii(descriptor, start, end - start);
    }

    private static bool? Flag(byte[] descriptor)
    {
        return Header(descriptor, 9, 9) && descriptor[8] <= 1 ? (bool?)(descriptor[8] == 1) : null;
    }

    private static int? Temperature(byte[] data)
    {
        // STORAGE_TEMPERATURE_DATA_DESCRIPTOR then InfoCount 16-byte records.
        if (!Header(data, 24, 40)) return null;
        int count = BitConverter.ToUInt16(data, 12);
        if (count == 0 || 24 + count * 16 > Word(data, 4)) return null;
        int? first = null;
        for (int i = 0; i < count; ++i)
        {
            int at = 24 + i * 16;
            int value = BitConverter.ToInt16(data, at + 2);
            if (value == short.MinValue) continue; // STORAGE_TEMPERATURE_VALUE_NOT_REPORTED
            if (BitConverter.ToUInt16(data, at) == 0) return value;
            if (!first.HasValue) first = value;
        }
        return first;
    }

    private static byte[] AtaSector(byte[] prediction)
    {
        // Interpret only the legacy ATA 30 x 12-byte attribute table. Attribute
        // names, thresholds and the six raw bytes are vendor-specific.
        if (prediction.Length != 516) return null;
        int version = BitConverter.ToUInt16(prediction, 4);
        if (version == 0 || version == 65535) return null;
        int checksum = 0, entries = 0;
        for (int i = 4; i < prediction.Length; i++) checksum += prediction[i];
        if ((checksum & 255) != 0) return null;
        var present = new bool[256];
        for (int i = 6; i < 366; i += 12)
        {
            int id = prediction[i];
            if (id == 0) continue;
            if (id == 255 || present[id]) return null;
            present[id] = true;
            entries++;
        }
        if (entries == 0) return null;
        byte[] result = new byte[512];
        Buffer.BlockCopy(prediction, 4, result, 0, 512);
        return result;
    }

    private static bool ValidFirmware(byte[] info)
    {
        if (!Header(info, 56, 56) || info[9] == 0 || Word(info, 4) != 24 + 32 * info[9]) return false;
        bool[] seen = new bool[256];
        for (int slot = 0; slot < info[9]; ++slot)
        {
            int at = 24 + 32 * slot;
            byte id = info[at + 8];
            if (id == 255 || seen[id] || Word(info, at) != 32 || Word(info, at + 4) != 32) return false;
            seen[id] = true;
        }
        return seen[info[10]] && (info[11] == 255 || seen[info[11]]);
    }

    private static byte[] Protocol(Query get, string key)
    {
        bool identify = key == "controller" || key == "ns";
        int size = identify ? 4096 : 512;
        byte[] request = new byte[48 + size];
        Put(request, 0, key == "controller" || key == "smart" ? 49u : 50u);
        Put(request, 8, 3); // ProtocolTypeNvme
        Put(request, 12, identify ? 1u : 2u);
        Put(request, 16, key == "controller" ? 1u : key == "ns" ? 0u : key == "smart" ? 2u : 3u);
        Put(request, 24, 40);
        Put(request, 28, (uint)size);
        if (!identify) Put(request, 44, 1); // RetainAsynEvent
        byte[] response = get(Property, request, request.Length);
        if (response.Length < request.Length || Word(response, 0) != 48 || Word(response, 4) != 48 ||
            Word(response, 8) != 3 || Word(response, 12) != Word(request, 12) ||
            Word(response, 24) != 40 || Word(response, 28) != size) return null;
        byte[] data = new byte[size];
        Buffer.BlockCopy(response, 48, data, 0, size);
        if (key == "controller" && Ascii(data, 24, 40).Length == 0) return null;
        if (key == "ns" && (BitConverter.ToUInt64(data, 0) == 0 || BitConverter.ToUInt64(data, 0) == ulong.MaxValue)) return null;
        if (key == "smart" && !Health.Valid(data)) return null;
        if (key == "slot" && ((data[0] & 7) == 0 || (data[0] & 0x88) != 0)) return null;
        return data;
    }

    private static DiskReport Collect(string name, string hint, Query get)
    {
        var r = new DiskReport { Model = name, Bus = hint };
        byte[] descriptor = get(Property, Request(0), 4096);
        uint bus = 0;
        if (Header(descriptor, 36, 36))
        {
            bus = Word(descriptor, 28);
            if (bus > 0 && bus < BusNames.Length) r.Bus = BusNames[bus];
            string vendor = Field(descriptor, 12), product = Field(descriptor, 16);
            if (product.Length != 0)
            {
                bool combine = vendor.Length != 0 && vendor != "ATA" && vendor != "NVMe" &&
                    !product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase);
                r.Model = combine ? vendor + " " + product : product;
            }
            r.Firmware = Field(descriptor, 20);
        }
        if (DiskInventory.IsProtected(r.Model))
            throw new InvalidOperationException("Выбранный диск исключён из диагностики.");
        byte[] number = get(Number, null, 12);
        if (number.Length == 12 && Word(number, 0) == 7 && Word(number, 4) <= int.MaxValue)
            r.Number = (int)Word(number, 4);
        var geometry = get(Geometry, null, 32);
        if (geometry.Length >= 32)
        {
            long bytes = BitConverter.ToInt64(geometry, 24);
            if (bytes > 0) r.Bytes = (ulong)bytes;
            uint sector = Word(geometry, 20);
            if (sector >= 512 && sector <= 65536 && (sector & (sector - 1)) == 0)
                r.LogicalSectorSize = (int)sector;
        }
        bool usb = bus == 7 || (hint ?? "").IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0;
        bool nvme = !usb && bus == 17;
        bool ata = !usb && (bus == 3 || bus == 11);
        if (usb) r.Bus = hint == "USB UASP" ? hint : "USB";
        if (nvme)
        {
            foreach (string key in new[] { "controller", "ns", "smart", "slot" })
            {
                byte[] data = Protocol(get, key);
                if (key == "controller" && data != null && DiskInventory.IsProtected(Ascii(data, 24, 40)))
                    throw new InvalidOperationException("Выбранный диск исключён из диагностики.");
                if (data != null) r.Pages[key] = data;
            }
            byte[] ctrl;
            if (r.Pages.TryGetValue("controller", out ctrl))
            {
                r.Model = Ascii(ctrl, 24, 40);
                string revision = Ascii(ctrl, 64, 8);
                if (revision.Length != 0) r.Firmware = revision;
            }
            byte[] smart;
            if (r.Pages.TryGetValue("smart", out smart))
            {
                int kelvin = BitConverter.ToUInt16(smart, 1);
                if (kelvin > 0 && kelvin != 65535) r.Temperature = kelvin - 273;
            }
            else r.Note = "Драйвер не вернул NVMe SMART.";
        }
        else
        {
            byte[] prediction = get(Predict, null, 516);
            if (prediction.Length == 516) r.PredictFailure = Word(prediction, 0) != 0;
            byte[] table = ata ? AtaSector(prediction) : null;
            if (table != null) r.Pages["ata"] = table;
            if (usb) r.Note = "USB может показывать модель и версию моста. Доступны только данные Windows.";
            else if (table == null) r.Note = "Полная таблица SMART недоступна через этот драйвер.";
        }
        if (!r.Temperature.HasValue) r.Temperature = Temperature(get(Property, Request(52), 536));
        r.SeekPenalty = Flag(get(Property, Request(7), 12));
        r.Trim = Flag(get(Property, Request(8), 12));
        if (nvme || ata)
        {
            // The NVMe firmware is shared by namespaces on a controller.
            // A namespace query alone may report a virtual slot numbered 0.
            byte[] input = new byte[16];
            Put(input, 0, 16);
            Put(input, 4, 16);
            if (nvme) Put(input, 8, 1); // STORAGE_HW_FIRMWARE_REQUEST_FLAG_CONTROLLER
            byte[] info = get(FirmwareInfo, input, 24 + 32 * 8);
            if (ValidFirmware(info)) r.Pages["fwinfo"] = info;
        }
        return r;
    }

    private static void Check(bool value)
    {
        if (!value) throw new InvalidOperationException("Disk metadata self-test failed.");
    }

    // Synthetic inputs only. Neither device discovery nor native I/O is used.
    internal static void SelfTest()
    {
        var descriptor = new byte[96];
        Put(descriptor, 0, 40); Put(descriptor, 4, 96); Put(descriptor, 16, 40);
        Put(descriptor, 20, 70); Put(descriptor, 24, 70); Put(descriptor, 28, 11);
        Encoding.ASCII.GetBytes("Sample").CopyTo(descriptor, 40);
        Encoding.ASCII.GetBytes("private").CopyTo(descriptor, 70);
        var prediction = new byte[516];
        prediction[0] = 1; prediction[4] = 1; prediction[6] = 9; prediction[515] = 246;
        var drive = new byte[32];
        Put(drive, 20, 4096); Put(drive, 28, 4);
        var temperature = new byte[56];
        Put(temperature, 0, 40); Put(temperature, 4, 56); temperature[12] = 2;
        temperature[27] = 128; temperature[40] = 1; temperature[42] = 33;
        var info = new byte[56];
        Put(info, 0, 56); Put(info, 4, 56); info[8] = info[9] = info[10] = info[32] = 1;
        info[11] = 255; Put(info, 24, 32); Put(info, 28, 32);
        Query fake = delegate(uint code, byte[] input, int size)
        {
            if (code == Predict) return prediction;
            if (code == Geometry) return drive;
            if (code == FirmwareInfo && descriptor[28] != 7)
            {
                Check(Word(input, 8) == (descriptor[28] == 17 ? 1 : 0));
                return info;
            }
            if (code == Number) return Empty;
            Check(code == Property);
            if (Word(input, 0) == 0) return descriptor;
            if (Word(input, 0) == 52) return temperature;
            if (Word(input, 0) == 7 || Word(input, 0) == 8) return Empty;
            Check(descriptor[28] == 17 && input.Length == size);
            var raw = (byte[])input.Clone();
            Put(raw, 0, 48); Put(raw, 4, 48);
            if (Word(input, 16) == 2)
            {
                Check(Word(input, 44) == 1 && size == 560);
                raw[49] = 45; raw[50] = 1;
            }
            return raw;
        };
        DiskReport ata = Collect("sample", "SATA", fake);
        Check(ata.Model == "Sample" && ata.Firmware == "" && ata.Bus == "SATA" && ata.PredictFailure == true &&
            ata.Pages["ata"].Length == 512 && ata.Temperature == 33 && ata.Pages.ContainsKey("fwinfo") &&
            ata.Bytes == (4UL << 32) && ata.LogicalSectorSize == 4096 && !ata.Trim.HasValue);
        descriptor[28] = 7;
        Check(Collect("sample", "USB", fake).Pages.Count == 0);
        descriptor[28] = 17;
        var nvme = Collect("sample", "NVMe", fake);
        Check(nvme.Pages.Count == 2 && nvme.Pages.ContainsKey("smart") && nvme.Temperature == 28);
        prediction[515]++;
        Check(AtaSector(prediction) == null);
        temperature[12] = 3;
        info[9] = 2;
        Check(Temperature(temperature) == null && !ValidFirmware(info));
        var missing = Collect("sample", "USB", delegate { return Empty; });
        Check(!missing.PredictFailure.HasValue && missing.Number == -1 && missing.Pages.Count == 0);
        Encoding.ASCII.GetBytes("WD_BLACK").CopyTo(descriptor, 40);
        int calls = 0;
        try
        {
            Collect("sample", "USB", delegate { calls++; return descriptor; });
        }
        catch (InvalidOperationException)
        {
            Check(calls == 1);
            return;
        }
        throw new InvalidOperationException("Protected model accepted.");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, [In] byte[] input, int length,
        [Out] byte[] output, int capacity, out int used, IntPtr overlapped);
}
