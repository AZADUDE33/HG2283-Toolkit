using System;
using System.IO;
using System.Text;

/// <summary>
/// Fail-closed checks for the P320 1024GB HG2283 HYV7 profile.
/// All offsets refer to payloads returned after successful miniport completion.
/// </summary>
public static class Qualification
{
    private static readonly byte[] FlashId = { 0xad, 0x7e, 0x28, 0x0b, 0, 0xc0, 0, 0 };

    private static void Require(bool pass, string problem)
    {
        if (!pass) throw new InvalidDataException(problem);
    }

    private static void Size(byte[] data, int expected)
    {
        Require(data != null && data.Length == expected, "Incomplete or unexpected controller response.");
    }

    private static int U16(byte[] b, int i) { return b[i] | (b[i + 1] << 8); }

    private static bool Uniform(byte[] data, int start, int end, byte value)
    {
        for (int i = start; i < end; i++)
            if (data[i] != value) return false;
        return true;
    }

    private static bool Match(byte[] data, int pos, byte[] expected)
    {
        for (int i = 0; i < expected.Length; i++)
            if (data[pos + i] != expected[i]) return false;
        return true;
    }

    public static void Rom(byte[] romInfo)
    {
        Size(romInfo, 4096);
        Require(romInfo[395] == 2 && Encoding.ASCII.GetString(romInfo, 410, 8) == "APR1M1R0",
            "Expected HG2283 APR1M1R0 in ROM mode.");
        Require(U16(romInfo, 0) == 0x8000 && Uniform(romInfo, 2, 21, 0) &&
                romInfo[21] == 8 && Uniform(romInfo, 22, 32, 0) && Match(romInfo, 384, FlashId),
            "Unexpected ROM configuration or flash ID.");
    }

    // APB System Info is the first response that contains the board token.
    // Only compare this token between APB samples, never to ROM's empty field.
    public static void Apb(byte[] romInfo, byte[] info)
    {
        Size(romInfo, 4096);
        Size(info, 4096);
        if (romInfo[395] == 1)
        {
            CheckApb(romInfo);
            for (int i = 116; i < 124; i++)
                Require(romInfo[i] == info[i], "Controller identity changed during APB.");
        }
        else Rom(romInfo);
        CheckApb(info);
    }

    private static void CheckApb(byte[] info)
    {
        Require(info[395] == 1 && Encoding.ASCII.GetString(info, 410, 8) == "APB1M3R0",
            "The APB1M3R0 loader did not report the expected mode.");

        // 4 channels x 4 CE, one 64 GiB die per CE, TLC, 16 KiB pages.
        Require(info[0] == 16 && info[1] == 4 && info[2] == 4 && info[3] == 0xad &&
                info[4] == 64 && Uniform(info, 5, 8, 0) && info[8] == 3 && info[9] == 16 &&
                U16(info, 10) == 4224 && U16(info, 12) == 1084 && info[14] == 0x42 &&
                info[15] == 1 && U16(info, 16) == 4 && U16(info, 18) == 2 &&
                Uniform(info, 20, 24, 0) && U16(info, 24) == 0xffff && Uniform(info, 26, 32, 0),
            "Unsupported NAND geometry. Expected the 16 CE P320 HYV7 layout.");
        Require(info[0x52] == 0 && (info[0x161] & 7) == 7 && (info[0x359] & 16) == 0 &&
                !Uniform(info, 116, 124, info[116]), "Unsupported board flags or missing board identity.");
    }

    public static void Fid(byte[] fid)
    {
        Size(fid, 512);
        for (int ce = 0; ce < 16; ce++)
            Require(Match(fid, ce * 8, FlashId), "Different NAND ID at CE " + ce + ".");
        Require(Uniform(fid, 128, 512, 0), "Unexpected active NAND beyond CE 15.");
    }

    private static byte[] Page(Func<string, byte[]> read, string name)
    {
        byte[] data = read(name);
        Size(data, 512);
        return data;
    }

    private static void Absent(Func<string, byte[]> read, string name)
    {
        byte flag = Page(read, name)[0];
        Require(flag == 255, "Unexpected peripheral response at " + name + ".");
    }

    /// <summary>Read only the fixed board profile and retain 98 bytes for InfoBlock.</summary>
    public static byte[] Fields(Func<string, byte[]> read)
    {
        if (read == null) throw new ArgumentNullException("read");
        Require(Page(read, "detect3b")[0] == 1, "Expected the power controller at 0x3B.");
        Absent(read, "detect25");
        Absent(read, "thermal48");
        Absent(read, "thermal71");
        Absent(read, "thermal70");

        Page(read, "bank0");
        byte[] die = Page(read, "bank2");
        Require(!Uniform(die, 0, die.Length, die[0]) && (die[18] & 0x11) == 0x11,
            "Missing CP1 or FT1 factory qualification.");
        byte[] fields = new byte[98];
        fields[0] = (byte)(die[3] & 127);
        fields[1] = die[13];
        byte[] flags = Page(read, "bank3");
        Require(!Uniform(flags, 0, flags.Length, flags[0]) &&
                (flags[1] & 0x80) != 0 && (flags[21] & 8) != 0,
            "Required factory flags are missing.");
        Buffer.BlockCopy(flags, 0, fields, 2, 32);
        Buffer.BlockCopy(Page(read, "bank4"), 0, fields, 34, 32);
        Buffer.BlockCopy(Page(read, "bank7"), 0, fields, 66, 32);
        return fields;
    }

    /// <summary>
    /// Check post-erase ScanBad data. A result above 60 still requires explicit
    /// authorization for the 64-block limit. The late limit always stays at one.
    /// </summary>
    public static int Scan(byte[] counts, byte[] criteria, byte[] plane)
    {
        Size(counts, 512);
        Size(criteria, 512);
        Size(plane, 2048);
        Require(U16(criteria, 0) == 15 && U16(criteria, 2) == 60 && Uniform(criteria, 4, 512, 0),
            "Unexpected factory defect criteria.");
        Require(Uniform(counts, 128, 512, 255) && Uniform(plane, 512, 2048, 255),
            "Unsupported defect table geometry.");

        int maximum = 0;
        for (int ce = 0; ce < 16; ce++)
        {
            int late = 0;
            // Each row is four uint16 values (early, read, program, erase).
            // Match each category independently to its four component planes.
            for (int column = 0; column < 8; column += 2)
            {
                int count = U16(counts, 8 * ce + column);
                int sum = 0;
                for (int p = 0; p < 4; p++)
                    sum += U16(plane, 32 * ce + 8 * p + column);
                Require(sum == count, "Plane totals disagree with CE " + ce + ".");
                if (column == 0) maximum = Math.Max(maximum, count);
                else late += count;
            }
            Require(late <= 1, "Too many late defects at CE " + ce + ".");
        }
        Require(maximum > 0, "Unexpected empty early defect list.");
        Require(maximum <= 64, "Early defects exceed the maximum of 64 per die.");
        return maximum;
    }

    public static int Progress(byte[] data, bool erase, int prev)
    {
        Size(data, 512);
        Require(prev >= -1 && prev <= 100, "Invalid previous progress.");
        Require(U16(data, 0) == (erase ? 0x08d0 : 0x10d1) &&
                U16(data, 4) == (erase ? 0x1302 : 0x0102), "Unexpected F1 operation status.");
        Require(data[3] == 0 && Uniform(data, 8, 12, 0), "Controller reported an F1 error.");
        Require(data[2] <= 100 && data[2] >= prev, "Invalid or regressing F1 progress.");
        return data[2];
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("An invalid qualification response was accepted.");
    }

    public static void SelfTest()
    {
        byte[] rom = new byte[4096], apb = new byte[4096];
        rom[1] = 0x80; rom[21] = 8; rom[395] = 2;
        Buffer.BlockCopy(FlashId, 0, rom, 384, 8);
        Encoding.ASCII.GetBytes("APR1M1R0", 0, 8, rom, 410);
        byte[] geometry = { 16, 4, 4, 0xad, 64, 0, 0, 0, 3, 16, 0x80, 16, 60, 4, 0x42,
                           1, 4, 0, 2, 0, 0, 0, 0, 0, 255, 255 };
        Buffer.BlockCopy(geometry, 0, apb, 0, geometry.Length);
        apb[116] = 1; apb[0x161] = 7; apb[395] = 1;
        Encoding.ASCII.GetBytes("APB1M3R0", 0, 8, apb, 410);
        Apb(rom, apb);
        byte[] changed = (byte[])apb.Clone();
        changed[116]++;
        Reject(delegate { Apb(apb, changed); });
        apb[24] ^= 1;
        Reject(delegate { Apb(rom, apb); });

        byte[] board = Fields(delegate(string name) {
            byte[] page = new byte[512];
            if (name == "detect3b") page[0] = 1;
            if (name == "detect25" || name.StartsWith("thermal", StringComparison.Ordinal)) page[0] = 255;
            if (name == "bank2") { page[18] = 17; page[3] = 255; page[13] = 5; }
            if (name == "bank3") { page[1] = 128; page[21] = 8; }
            if (name == "bank4") page[0] = 4;
            if (name == "bank7") page[31] = 7;
            return page;
        });
        Require(board.Length == 98 && board[0] == 127 && board[1] == 5 && board[3] == 128 &&
                board[23] == 8 && board[34] == 4 && board[97] == 7, "Board field layout mismatch.");

        byte[] ids = new byte[512];
        for (int i = 0; i < 16; i++) Buffer.BlockCopy(FlashId, 0, ids, i * 8, 8);
        Fid(ids);
        ids[128] = 1;
        Reject(delegate { Fid(ids); });
        ids[128] = 0;
        ids[120] ^= 1;
        Reject(delegate { Fid(ids); });

        byte[] counts = new byte[512], plane = new byte[2048], criteria = new byte[512];
        for (int i = 128; i < counts.Length; i++) counts[i] = 255;
        for (int i = 512; i < plane.Length; i++) plane[i] = 255;
        criteria[0] = 15;
        criteria[2] = 60;
        Reject(delegate { Scan(counts, criteria, plane); });
        foreach (byte value in new byte[] { 1, 60, 61, 64 })
        {
            counts[120] = plane[504] = value;
            Require(Scan(counts, criteria, plane) == value, "ScanBad boundary mismatch.");
        }
        counts[120] = plane[504] = 65;
        Reject(delegate { Scan(counts, criteria, plane); });
        counts[120] = 60;
        Reject(delegate { Scan(counts, criteria, plane); });
        plane[504] = 60;
        counts[122] = plane[506] = 1;
        Require(Scan(counts, criteria, plane) == 60, "Late defect boundary mismatch.");
        counts[126] = plane[510] = 1;
        Reject(delegate { Scan(counts, criteria, plane); });

        byte[] status = new byte[512];
        status[0] = 0xd0; status[1] = 8; status[2] = 42; status[4] = 2; status[5] = 0x13;
        Require(Progress(status, true, -1) == 42, "Progress mismatch.");
        Reject(delegate { Progress(status, false, -1); });
        Reject(delegate { Progress(status, true, 43); });
        status[0] = 0xd1; status[1] = 16; status[2] = 100; status[5] = 1;
        Require(Progress(status, false, 13) == 100, "Preformat status mismatch.");
        status[11] = 1;
        Reject(delegate { Progress(status, false, 13); });
        status[11] = 0;
        status[3] = 1;
        Reject(delegate { Progress(status, false, 13); });
        Reject(delegate { Rom(new byte[4096]); });
        Reject(delegate { Fields(delegate(string name) { return new byte[512]; }); });
    }
}
