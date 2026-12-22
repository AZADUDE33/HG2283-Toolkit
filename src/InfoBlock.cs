using System;
using System.IO;

/// <summary>
/// Assemble the two HYV7 F1 preformat pages from caller-provided inputs.
/// The DLL is treated strictly as bytes. No executable code is loaded from it.
/// </summary>
public static class InfoBlock
{
    public const int ApiSize = 14502400;
    public const string ApiSha256 = "a1a9ffe8e7cdf0d5d278037717da697ce821fad6b3c1b9b3df0eb4f5df7d06cd";
    private const int Page = Firmware.PageSize;
    private const int Template = 0x4368a0;
    private const string TemplateSha256 = "ca629d3f4ab5fdf3eb6527a01cbfef6791ba69a1febe592c4a93538c7b27c609";
    private const int ChecksumOffset = Page - 4;

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }

    private static void VerifyApi(byte[] api)
    {
        Require(Firmware.Matches(api, 0, ApiSize, ApiSha256), "Expected HYV7 v1.3.4 PCIe_MPAPI.dll.");
        Require(Firmware.Matches(api, Template, Page, TemplateSha256), "InfoBlock template mismatch.");
    }

    /// <summary>Resolve the DLL one directory above the selected package's Bin directory.</summary>
    public static byte[] LoadApi(string binPath)
    {
        if (String.IsNullOrWhiteSpace(binPath)) throw new ArgumentException("Select APF1M3R0.bin.", "binPath");
        string folder = Path.GetDirectoryName(Path.GetFullPath(binPath));
        Require(!String.IsNullOrEmpty(folder), "Missing Bin directory.");
        byte[] api = Firmware.ReadLocal(Path.Combine(folder, "..", "PCIe_MPAPI.dll"), ApiSize);
        VerifyApi(api);
        return api;
    }

    private static byte[] Snapshot(byte[] input, int length, string name)
    {
        Require(input != null && input.Length == length, "Invalid " + name + " length.");
        return (byte[])input.Clone();
    }

    private static void Put16(byte[] data, int index, int value)
    {
        data[index] = (byte)(value & 255);
        data[index + 1] = (byte)(value >> 8);
    }

    // The pinned DLL holds word defaults in fixed assignments. Read the
    // immediate or zero and verify its destination without executing the DLL.
    private static void Words(byte[] api, int pos, int end, byte[] pair, int target, int count)
    {
        for (int i = 0; i < count; ++i)
        {
            int word;
            if (api[pos] == 0x33)
            {
                word = 0;
                pos += 2;
            }
            else
            {
                Require(api[pos] >= 0xb8 && api[pos] <= 0xba, "Missing InfoBlock default.");
                word = BitConverter.ToUInt16(api, pos + 1);
                pos += 5;
            }
            int dest = target + 2 * i;
            if (target == 0x832 && i >= 40) dest = 0x918 + 2 * (i - 40);
            Require(BitConverter.ToInt32(api, pos + 6) == dest, "Unexpected InfoBlock field position.");
            Put16(pair, dest, word);
            pos += 10;
        }
        Require(pos == end, "Unexpected InfoBlock table length.");
    }

    private static byte[] ProfileRow(byte[] api, int start, int length)
    {
        // Fixed hexadecimal resource rows for Hynix V7 512 Gb, BGA152.
        string row = System.Text.Encoding.ASCII.GetString(api, start, length * 2);
        Require(row.StartsWith("040B0B", StringComparison.Ordinal) && api[start + length * 2] == ',',
            "Profile table selection mismatch.");
        byte[] result = new byte[length];
        for (int i = 0; i < length; ++i) result[i] = Convert.ToByte(row.Substring(i * 2, 2), 16);
        return result;
    }

    private static void ApplyTiming(byte[] api, byte[] pair, byte[] sdll)
    {
        byte[] odt = ProfileRow(api, 0xd00308, 37);
        for (int i = 0; i < 36; ++i)
            Require(odt[1 + i] == sdll[8 + i], "Package ODT differs from SDLL.");
        byte[] row = ProfileRow(api, 0xc9444f, 34);
        const int tt = 3;
        Buffer.BlockCopy(row, tt, pair, 0xbf, 9);
        Buffer.BlockCopy(row, tt + 9, pair, 0xc9, 9);
        pair[0x818] |= (byte)((row[tt + 18] & 1) << 2);
        Buffer.BlockCopy(row, tt + 19, pair, 0xd7, 3);
        Buffer.BlockCopy(row, tt + 22, pair, 0x516, 4);
        Buffer.BlockCopy(row, tt + 26, pair, 0x51d, 4);
        pair[0xbe] |= (byte)((row[tt + 30] & 1) << 4);
    }

    private static void ApplyIdentity(byte[] pair, byte[] controller, byte[] ns)
    {
        Require(BitConverter.ToUInt64(ns, 0) == 2000409264UL, "Expected the 1 TB P320 namespace geometry.");
        for (int i = 0; i < 8; ++i)
            Require(ns[104 + i] == ns[120 + i], "Namespace NGUID and EUI identifiers disagree.");
        for (int i = 0; i < 3; ++i)
            Require(controller[73 + i] == ns[122 - i], "Controller and namespace OUI differ.");
        Buffer.BlockCopy(controller, 4, pair, 6, 20);
        Buffer.BlockCopy(controller, 24, pair, 0x22, 40);
        Buffer.BlockCopy(ns, 0, pair, 0x4c, 8);
        pair[0x54] = pair[0x55] = 3;
        Put16(pair, 0x400, 0x1ed0);
        Put16(pair, 0x402, 0x1ed0);
        Buffer.BlockCopy(controller, 73, pair, 0x404, 3);
        pair[0x407] = 0;
        Put16(pair, 0x40c, 0x2283);
        Put16(pair, 0x40e, 0x2283);
        Buffer.BlockCopy(ns, 120, pair, 0x440, 8);
        for (int i = 0xfdc; i < 0xfec; ++i) pair[i] = 0x20;
    }

    private static void ApplyProfile(byte[] api, byte[] pair)
    {
        pair[0x62] = 0;
        pair[0x6e] = 0x90;
        pair[0x74] = 0x19;
        pair[0x8f] = 0x9d;
        pair[0x90] = 0;
        // Retain the template's disabled temperature override.
        Require(BitConverter.ToUInt32(pair, 0xec) == 0, "Unexpected template temperature override.");
        Firmware.Put32(pair, 0x15e, 50000);
        Put16(pair, 0x162, 3000);
        pair[0x25d] = 0;
        Put16(pair, 0x569, 0xa0);
        pair[0x592] = 255;
        Words(api, 0x20c76c, 0x20c76c + 45, pair, 0x5ba, 3);
        Words(api, 0x20c7b7, 0x20c7b7 + 45, pair, 0x5c2, 3);
        for (int i = 0x5d1; i < 0x5dc; i += 2) pair[i] = 255;
        Firmware.Put32(pair, 0x664, 1000);
        Firmware.Put32(pair, 0x668, 1000);
        Firmware.Put32(pair, 0x684, 5000);
        Firmware.Put32(pair, 0x688, 45000);
        Array.Clear(pair, 0x700, 200);
        Words(api, 0x146569, 0x146569 + 0x21c, pair, 0x700, 36);
        pair[0x800] = 0x18;
        pair[0x816] |= 2;
        pair[0x818] = (byte)((pair[0x818] | 2) & 0xde);
        pair[0x819] &= 254;
        Words(api, 0x20b3ae, 0x20b3ae + 0x366, pair, 0x832, 60);
        pair[0x882] = 255;
        pair[0x883] = 0x3b;
        pair[0x8d5] = 0x65;
        pair[0x8d6] = pair[0x8d7] = 0;
        pair[0x8de] = 1;
        pair[0x8df] = 0x65;
        Firmware.Put32(pair, 0x984, 0x600000);
        Firmware.Put32(pair, 0x988, 0x340000);
        Put16(pair, 0x98c, 1000);
    }

    /// <summary>
    /// Return the 8192-byte InfoBlock and SDLL pair. The caller must authenticate
    /// the original Identify pages and bind all five inputs to the target.
    /// The returned buffer contains private board data. Keep it out of logs.
    /// </summary>
    public static byte[] Build(byte[] api, byte[] controller, byte[] ns, byte[] sdll, byte[] fields)
    {
        byte[] data = Snapshot(api, ApiSize, "PCIe_MPAPI.dll");
        VerifyApi(data);
        byte[] timing = Firmware.CheckedSdll(sdll);
        byte[] id = Snapshot(controller, Page, "Identify Controller");
        byte[] space = Snapshot(ns, Page, "Identify Namespace");
        byte[] board = Snapshot(fields, 98, "board fields");
        byte[] pair = new byte[2 * Page];
        try
        {
            Require((board[0] & 0x80) == 0, "Expected masked board fields.");
            Buffer.BlockCopy(data, Template, pair, 0, Page);
            ApplyIdentity(pair, id, space);
            ApplyProfile(data, pair);
            ApplyTiming(data, pair, timing);
            Buffer.BlockCopy(board, 2, pair, 0x164, 96);
            Buffer.BlockCopy(board, 0, pair, 0x1c4, 2);
            Buffer.BlockCopy(timing, 0, pair, Page, Page);
            Firmware.Put32(pair, ChecksumOffset, Firmware.PageCrc(pair, pair.Length, 0, ChecksumOffset));
            return pair;
        }
        catch
        {
            Array.Clear(pair, 0, pair.Length);
            throw;
        }
        finally
        {
            Array.Clear(board, 0, board.Length);
            Array.Clear(id, 0, id.Length);
            Array.Clear(space, 0, space.Length);
            Array.Clear(timing, 0, timing.Length);
        }
    }

    public static void SelfTest()
    {
        byte[] pair = new byte[2 * Page];
        for (int i = 0; i < pair.Length; ++i) pair[i] = (byte)(i & 255);
        Require(Firmware.PageCrc(pair, pair.Length, 0, ChecksumOffset) == 0x4ebdc345u,
            "InfoBlock CRC self-test failed.");
        try { Build(new byte[12], null, null, null, null); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("InfoBlock accepted a truncated package.");
    }
}
