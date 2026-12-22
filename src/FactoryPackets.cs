using System;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Fixed HG2283 HYV7 F1 miniport packets. Builds independent byte arrays only.
/// The caller owns device qualification, authorization, ordering and completion
/// checks. Issue a successful Prepare before each vendor command, never Identify.
/// </summary>
public static class FactoryPackets
{
    private const int Sqe = 52;
    private const int Payload = 152;
    private const int RamLength = 575488;
    private const int StreamLength = 1042432;
    private const int Page = 4096;

    // Keep only a digest, for as long as the returned array remains reachable.
    // Transport must transmit its own private copy after checking that copy.
    private static readonly ConditionalWeakTable<byte[], byte[]> Issued =
        new ConditionalWeakTable<byte[], byte[]>();

    private static byte[] Seal(byte[] packet)
    {
        using (SHA256 sha = SHA256.Create())
            Issued.Add(packet, sha.ComputeHash(packet));
        return packet;
    }

    internal static bool IsOriginal(byte[] packet, byte[] snapshot)
    {
        byte[] expected;
        if (packet == null || snapshot == null || packet.Length != snapshot.Length ||
            !Issued.TryGetValue(packet, out expected)) return false;
        using (SHA256 sha = SHA256.Create())
        {
            byte[] actual = sha.ComputeHash(snapshot);
            for (int i = 0; i < actual.Length; i++)
                if (actual[i] != expected[i]) return false;
        }
        return true;
    }

    private static void Put(byte[] b, int pos, int value)
    {
        for (int i = 0; i < 4; i++)
            b[pos + i] = unchecked((byte)(value >> (8 * i)));
    }

    private static uint Word(byte[] b, int pos)
    {
        return b[pos] | ((uint)b[pos + 1] << 8) |
            ((uint)b[pos + 2] << 16) | ((uint)b[pos + 3] << 24);
    }

    private static byte[] Frame(int op, int length, int timeout, int selector,
        int offset = 0, int total = 0)
    {
        // SRB_IO_CONTROL, vendor extension, SQE, empty CQE, five DWORDs,
        // payload and one trailing zero. Lengths include the trailing byte.
        if (length < 0 || length > 65536 || length % 512 != 0)
            throw new ArgumentOutOfRangeException("length");
        int direction = op == 6 ? 2 : op - 0xd0;
        if (direction < 0 || direction > 2 || (direction == 0) != (length == 0))
            throw new ArgumentException("Invalid miniport data direction.");

        byte[] packet = new byte[Payload + length + 1];
        Put(packet, 0, 28);
        Encoding.ASCII.GetBytes("NvmeMini", 0, 8, packet, 4);
        Put(packet, 12, timeout);
        Put(packet, 16, unchecked((int)0xe0002000));
        Put(packet, 24, packet.Length - 28);
        Put(packet, 132, direction);
        if (direction == 1) Put(packet, 140, packet.Length);
        Put(packet, 148, packet.Length);

        packet[Sqe] = (byte)op;
        if (op == 6)
        {
            Put(packet, Sqe + 40, 1); // Identify Controller, CNS = 1
            return Seal(packet);
        }

        Put(packet, Sqe + 40, length / 4);
        Put(packet, Sqe + 48, selector);
        Put(packet, Sqe + 52, offset);
        Put(packet, Sqe + 56, total);
        // CRC16-XMODEM covers all 64 bytes with the last two still zero.
        int crc = 0;
        for (int p = Sqe; p < Sqe + 64; p++)
        {
            crc ^= packet[p] << 8;
            for (int bit = 0; bit < 8; bit++)
                crc = ((crc << 1) ^ ((crc & 0x8000) == 0 ? 0 : 0x1021)) & 0xffff;
        }
        packet[Sqe + 62] = (byte)(crc >> 8);
        packet[Sqe + 63] = (byte)(crc & 0xff);
        // Outbound data must be copied into the packet before sealing.
        return direction == 1 ? packet : Seal(packet);
    }

    public static byte[] Prepare(bool ram = false)
    {
        return Frame(0xd0, 0, ram ? 10 : 60, 0, 0x48464353);
    }

    public static byte[] Read(string name, bool ram = false)
    {
        int seconds = ram ? 10 : 60;
        switch (name)
        {
            case "identify": return Frame(6, 4096, 10, 0);
            case "info":     return Frame(0xd2, 4096, seconds, 0x80);
            case "fid":      return Frame(0xd2, 512, seconds, 0x90);
            case "window":   return Frame(0xd2, 4096, seconds, 0xd2);
            case "counts":   return Frame(0xd2, 512, seconds, 0x88);
            case "list":     return Frame(0xd2, 4096, seconds, 0x88);
            case "plane":    return Frame(0xd2, 2048, seconds, 0x188);
            case "criteria": return Frame(0xd2, 512, seconds, 0x14180890);
            case "status":   return Frame(0xd2, 512, seconds, 0xe0);
            case "bank0": case "bank2": case "bank3": case "bank4": case "bank7":
                return Frame(0xd2, 512, seconds, 0x9081, name[4] - '0');
            case "detect3b":  return Frame(0xd2, 512, 10, 0xf2, 0x3b00);
            case "detect25":  return Frame(0xd2, 512, 10, 0xf2, 0x2500);
            case "thermal48": return Frame(0xd2, 512, 10, 0x1f2, 0x4800);
            case "thermal71": return Frame(0xd2, 512, 10, 0x1f2, 0x7100);
            case "thermal70": return Frame(0xd2, 512, 10, 0x1f2, 0x7000);
            default: throw new ArgumentException("Unknown service read.", "name");
        }
    }

    public static byte[] Register(int index)
    {
        if (index < 0 || index > 1) throw new ArgumentOutOfRangeException("index");
        byte[] packet = Frame(0xd1, 512, 10, 0x122, index == 0 ? 0x800430 : 0x800420);
        if (index == 0) packet[Payload] = 10;
        return Seal(packet);
    }

    private static void Verify(byte[] b, int pos, int count, string digest)
    {
        using (SHA256 sha = SHA256.Create())
        {
            string actual = BitConverter.ToString(sha.ComputeHash(b, pos, count)).Replace("-", "");
            if (!String.Equals(actual, digest, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Packet or HYV7 profile digest mismatch.");
        }
    }

    private static byte[] Snapshot(byte[] data, int length)
    {
        if (data == null || data.Length != length)
            throw new ArgumentException("Missing or incorrectly sized service payload.");
        return (byte[])data.Clone();
    }

    public static byte[] RamPart(byte[] burner, int index)
    {
        if (index < 0 || index >= 12) throw new ArgumentOutOfRangeException("index");
        byte[] copy = Snapshot(burner, RamLength);
        Verify(copy, 0, RamLength, "61fefdf61a7120c279823c12f952d6dc3ced2014968df6c70c31bd412aa3660f");
        // The final 16 KiB of every PRAM transfer are zero padding.
        // Advance by the unpadded size, including for the partial final block.
        int start = index * 49152;
        int count = Math.Min(49152, RamLength - start);
        byte[] packet = Frame(0xd1, count + 16384, 10, index == 11 ? 0x612 : 0x212, start, RamLength);
        Buffer.BlockCopy(copy, start, packet, Payload, count);
        return Seal(packet);
    }

    public static byte[] StartRam() { return Frame(0xd0, 0, 10, 0x202); }

    // Type 13h erases NAND. Only the separately authorized F1 path may submit this.
    public static byte[] Erase() { return Frame(0xd0, 0, 60, 0x1308); }

    private static void CheckCalibration(byte[] data, int pos)
    {
        // The caller checks all 16 CE windows against the live System Info.
        // Recheck the marker and the invariant HYV7 clock / ODT profile here.
        if (Word(data, pos + 4) != 0x22832283)
            throw new ArgumentException("SDLL marker mismatch.");
        Verify(data, pos + 8, 36, "62a034e0bd3583ae163f1171b644bae7a29003d6c07a4e4840900fd7bb1b44ce");
    }

    private static uint PairChecksum(byte[] pair)
    {
        // InfoBlock CRC covers both pages, with byte 0xffc to 0xfff cleared.
        uint state = 0;
        for (int i = 0; i < pair.Length; i++)
        {
            uint value = (i >= 0xffc && i < Page) ? 0u : pair[i];
            for (int bit = 0; bit < 8; bit++)
            {
                bool mix = (((state >> 31) ^ (value >> bit)) & 1) != 0;
                state = (state << 1) ^ (mix ? 0x04c11db7u : 0u);
            }
        }
        return state;
    }

    public static byte[] Preformat(byte[] pair)
    {
        byte[] copy = Snapshot(pair, 2 * Page);
        try
        {
            CheckCalibration(copy, Page);
            if (Word(copy, 0x4c) != 2000409264 || Word(copy, 0x50) != 0 ||
                Word(copy, 0x400) != 0x1ed01ed0 || Word(copy, 0x40c) != 0x22832283 ||
                copy[0x90] != 0 || Word(copy, 0xec) != 0 || copy[0x883] != 0x3b ||
                Word(copy, 0xffc) != PairChecksum(copy))
                throw new ArgumentException("InfoBlock profile or two-page checksum mismatch.");
            byte[] packet = Frame(0xd1, copy.Length, 60, 0x110);
            Buffer.BlockCopy(copy, 0, packet, Payload, copy.Length);
            return Seal(packet);
        }
        finally { Array.Clear(copy, 0, copy.Length); }
    }

    public static byte[] FirmwarePart(byte[] stream, int index)
    {
        if (index < 0 || index >= 16) throw new ArgumentOutOfRangeException("index");
        byte[] copy = Snapshot(stream, StreamLength);
        try
        {
            // Pin only the invariant ID page and main image. The final page
            // comes from the target controller and must match Preformat.
            Verify(copy, 0, StreamLength - Page, "8c524c58fa3b1e0f45bb15d923be4251d550be8165b9154559b079642e9cae07");
            CheckCalibration(copy, StreamLength - Page);
            int start = index * 65536;
            int count = Math.Min(65536, StreamLength - start);
            byte[] packet = Frame(0xd1, count, 180, index == 15 ? 0x630 : 0x230, start, StreamLength);
            Buffer.BlockCopy(copy, start, packet, Payload, count);
            return Seal(packet);
        }
        finally { Array.Clear(copy, 0, copy.Length); }
    }

    private static void Reject(Action test)
    {
        try { test(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Invalid packet input accepted.");
    }

    public static void SelfTest()
    {
        // SHA-256 of concatenated binary SHA-256 digests of the fixed requests.
        // This fixture excludes responses, board fields and all firmware bytes.
        byte[][] packets = {
            Read("identify"), Prepare(true), Read("info", true), Register(0), Register(1),
            StartRam(), Prepare(), Read("info"), Read("fid"), Read("window"), Read("counts"),
            Read("plane"), Read("criteria"), Read("status"), Read("bank0"), Read("bank2"),
            Read("bank3"), Read("bank4"), Read("bank7"), Read("detect3b"), Read("detect25"),
            Read("thermal48"), Read("thermal71"), Read("thermal70"), Erase(), Read("list")
        };
        byte[] hashes = new byte[packets.Length * 32];
        using (SHA256 sha = SHA256.Create())
            for (int i = 0; i < packets.Length; i++)
                Buffer.BlockCopy(sha.ComputeHash(packets[i]), 0, hashes, 32 * i, 32);
        Verify(hashes, 0, hashes.Length, "16024d64adfe289f3cdd7959b1b9f632c13954bb026af6dad7af1a204e60631e");
        foreach (byte[] packet in packets)
        {
            byte[] copy = (byte[])packet.Clone();
            if (!IsOriginal(packet, copy) || IsOriginal(copy, packet))
                throw new InvalidOperationException("Packet origin check failed.");
            copy[Sqe] ^= 1;
            if (IsOriginal(packet, copy))
                throw new InvalidOperationException("Changed packet accepted.");
        }

        Reject(delegate { Read("bank1"); });
        Reject(delegate { Register(2); });
        Reject(delegate { RamPart(new byte[RamLength], 0); });
        Reject(delegate { RamPart(null, 12); });
        Reject(delegate { Preformat(new byte[8192]); });
        Reject(delegate { FirmwarePart(new byte[StreamLength], 0); });
        Reject(delegate { FirmwarePart(null, 16); });
    }
}
