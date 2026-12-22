using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Offline assembly for one HG2283 HYV7 F1 profile. All firmware and timing
/// bytes come from the caller. No controller commands or file writes.
/// </summary>
public static class Firmware
{
    public const int ImageSize = 1622016;
    public const int PageSize = 4096;
    public const int BurnerSize = 575488;
    public const int MainSize = 1034240;
    public const int StreamSize = PageSize + MainSize + PageSize;
    public const string ImageSha256 = "d80c4f4ecb6e4ea5eb05e63e18f8097b715282afffb0327c4f493ed3e45aaab7";

    private const int Sector = 512;
    private const int BurnerStart = Sector + PageSize;
    private const int MainStart = BurnerStart + BurnerSize;
    private const string BurnerSha256 = "61fefdf61a7120c279823c12f952d6dc3ced2014968df6c70c31bd412aa3660f";
    private const string MainSha256 = "aa968c9c8be2fe24ce11b78b4983812f21ebf16a617cab7b21c090e736d448cc";
    private const string PatchedIdSha256 = "799639e380db71692dc0ce2cd25809fa34e7bec273ec5290876c65dfdae2ce32";
    private const string OdtSha256 = "62a034e0bd3583ae163f1171b644bae7a29003d6c07a4e4840900fd7bb1b44ce";

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }

    internal static bool Matches(byte[] data, int start, int length, string hash)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] digest = sha.ComputeHash(data, start, length);
            return BitConverter.ToString(digest).Replace("-", "").Equals(hash, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static uint BigEndian(byte[] data, int index, int size)
    {
        uint result = 0;
        for (int i = 0; i < size; ++i) result = (result << 8) | data[index + i];
        return result;
    }

    private static int Little16(byte[] data, int index)
    {
        return data[index] | (data[index + 1] << 8);
    }

    internal static void Put32(byte[] data, int index, uint value)
    {
        for (int i = 0; i < 4; ++i) data[index + i] = (byte)((value >> (8 * i)) & 255);
    }

    private static void CheckSection(byte[] image, int entry, int start, int size, int sumOffset, string hash)
    {
        Require(BigEndian(image, entry, 2) == size / Sector && BigEndian(image, entry + 2, 4) == start / Sector,
            "Unexpected sector count or location in APF1M3R0.");
        int sum = 0;
        for (int i = start; i < start + size; ++i) sum += image[i];
        Require((sum & 65535) == BigEndian(image, sumOffset, 2), "Firmware section checksum failed.");
        Require(Matches(image, start, size, hash), "Firmware section SHA-256 mismatch.");
    }

    private static void VerifyImage(byte[] image)
    {
        Require(BigEndian(image, 0, 4) == 0x43531719 && Encoding.ASCII.GetString(image, 4, 3) == "1M3" &&
            BigEndian(image, 7, 4) == BurnerSize && image[0x25] == 2 && BigEndian(image, 0x7a, 3) == ImageSize,
            "Unrecognized APF1M3R0 container.");
        Require(Encoding.ASCII.GetString(image, 128, 12) == "APF1M3R00003" &&
            Encoding.ASCII.GetString(image, 160, 12) == "APB1M3R00003" &&
            Encoding.ASCII.GetString(image, 192, 12) == "APF1M3R00003" &&
            Encoding.ASCII.GetString(image, Sector, 2) == "ID", "Unexpected APF/APB revision or missing ID page.");
        CheckSection(image, 0xb2, BurnerStart, BurnerSize, 11, BurnerSha256);
        CheckSection(image, 0xd2, MainStart, MainSize, 18, MainSha256);
        for (int i = MainStart + MainSize; i < ImageSize; ++i)
            Require(image[i] == 255, "Unexpected data in APF padding.");
        Require(Matches(image, 0, ImageSize, ImageSha256), "APF1M3R0.bin SHA-256 mismatch.");
    }

    internal static byte[] ReadLocal(string path, int size)
    {
        if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("Select a local package file.", "path");
        string full = Path.GetFullPath(path);
        Require(!full.StartsWith(@"\\", StringComparison.Ordinal) && full.IndexOf(':', 2) < 0,
            "Select a local package file.");
        byte[] image = new byte[size];
        using (FileStream reader = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Require(reader.Length == size, "Expected " + size + " bytes in " + Path.GetFileName(full) + ".");
            int offset = 0;
            while (offset < image.Length)
            {
                int bytes = reader.Read(image, offset, image.Length - offset);
                if (bytes == 0) throw new EndOfStreamException("Truncated package file.");
                offset += bytes;
            }
        }
        return image;
    }

    /// <summary>Read the exact reference package. A matching hash does not establish board compatibility.</summary>
    public static byte[] Inspect(string binPath)
    {
        byte[] image = ReadLocal(binPath, ImageSize);
        VerifyImage(image);
        return image;
    }

    private static byte[] VerifiedCopy(byte[] image)
    {
        Require(image != null && image.Length == ImageSize, "Invalid APF1M3R0.bin length.");
        byte[] copy = (byte[])image.Clone();
        VerifyImage(copy);
        return copy;
    }

    /// <summary>Extract the exact unpadded RAM loader from the verified source.</summary>
    public static byte[] Burner(byte[] image)
    {
        byte[] loader = new byte[BurnerSize];
        Buffer.BlockCopy(VerifiedCopy(image), BurnerStart, loader, 0, BurnerSize);
        return loader;
    }

    private static void CheckWindows(byte[] page)
    {
        // Each of the four channels carries four CE positions. The write
        // window starts 128 bytes after its corresponding read window.
        const int scale = (2000000 / 1066) / 4;
        for (int ce = 0; ce < 16; ++ce)
        {
            int channel = ce % 4;
            int mdll = Little16(page, 0x8e + 2 * channel);
            Require(mdll > 0 && mdll < 65535, "Invalid MDLL on channel " + channel + ".");
            int read = 0x296 + 0x100 * channel + 0x10 * (ce / 4);
            for (int direction = 0; direction < 2; ++direction)
            {
                int offset = read + 128 * direction;
                int low = Little16(page, offset);
                int high = Little16(page, offset + 2);
                Require(low < high && high < 65535 && scale * (high - low) >= 400 * (mdll + 12),
                    "Invalid SDLL " + (direction == 0 ? "read" : "write") + " window on CE" + ce + ".");
            }
        }
    }

    internal static byte[] CheckedSdll(byte[] sdll)
    {
        Require(sdll != null && sdll.Length == PageSize, "Expected one 4096-byte SDLL page.");
        byte[] page = (byte[])sdll.Clone();
        Require(BigEndian(page, 0, 4) == 0x00000700 && BigEndian(page, 4, 4) == 0x83228322,
            "Unexpected SDLL profile header.");
        Require(page[8] == 11 && page[9] == 11 && Matches(page, 8, 36, OdtSha256),
            "SDLL clock or ODT profile mismatch.");
        CheckWindows(page);
        return page;
    }

    /// <summary>Cross-check the supplied SDLL against this session's APB System Info.</summary>
    public static void ValidateSdll(byte[] sdll, byte[] systemInfo)
    {
        byte[] page = CheckedSdll(sdll);
        Require(systemInfo != null && systemInfo.Length == PageSize, "Expected 4096-byte APB System Info.");
        byte[] info = (byte[])systemInfo.Clone();
        Require(Encoding.ASCII.GetString(info, 410, 8) == "APB1M3R0" &&
            info[0] == 16 && info[1] == 4 && info[3] == 0xad && info[15] == 1 &&
            Little16(info, 24) == 65535 && BigEndian(info, 26, 4) == 0 && Little16(info, 30) == 0,
            "Expected APB1M3R0 with four channels and 16 single-die CE positions.");
        Require(BigEndian(page, 0, 4) == BigEndian(info, 384, 4), "SDLL and APB profile headers differ.");
    }

    internal static uint PageCrc(byte[] page, int length, uint seed, int checksumOffset)
    {
        // Input bits are taken LSB first and fed into the high end of the CRC.
        uint state = seed;
        for (int i = 0; i < length; ++i)
        {
            uint value = i >= checksumOffset && i < checksumOffset + 4 ? 0u : page[i];
            for (int bit = 0; bit < 8; ++bit)
            {
                uint feedback = ((state >> 31) ^ (value >> bit)) & 1u;
                state = (state << 1) ^ (feedback == 0 ? 0u : 0x04c11db7u);
            }
        }
        return state;
    }

    /// <summary>
    /// Assemble the F1 transfer segment. The caller must establish that the
    /// calibration comes from the intended board. No preformat page is included.
    /// </summary>
    public static byte[] BuildStream(byte[] image, byte[] sdll)
    {
        byte[] source = VerifiedCopy(image);
        byte[] timing = CheckedSdll(sdll);
        byte[] result = new byte[StreamSize];
        Buffer.BlockCopy(source, Sector, result, 0, PageSize);
        Put32(result, 16, 0x22831ed0);
        Put32(result, 114, 0x22831ed0);
        result[0x2c8] = 1;
        result[0x5f] = result[0x60] = 3;
        Put32(result, 20, PageCrc(result, PageSize, 0x8299, 20));
        Require(Matches(result, 0, PageSize, PatchedIdSha256), "Patched F1 ID page verification failed.");
        Buffer.BlockCopy(source, MainStart, result, PageSize, MainSize);
        Buffer.BlockCopy(timing, 0, result, PageSize + MainSize, PageSize);
        return result;
    }

    private static void ExpectInvalid(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Firmware self-test accepted invalid input.");
    }

    /// <summary>Exercise layout, CRC and all 32 timing boundaries using only synthetic data.</summary>
    public static void SelfTest()
    {
        Require(StreamSize == 1042432 && StreamSize / 65536 == 15 && StreamSize % 65536 == 59392,
            "Incorrect F1 segment length.");
        ExpectInvalid(delegate { Burner(null); });
        ExpectInvalid(delegate { Burner(new byte[ImageSize - 1]); });
        ExpectInvalid(delegate { Burner(new byte[ImageSize]); });
        ExpectInvalid(delegate { CheckedSdll(new byte[PageSize - 1]); });
        ExpectInvalid(delegate { CheckedSdll(new byte[PageSize]); });
        byte[] page = new byte[PageSize];
        for (int i = 0; i < page.Length; ++i) page[i] = (byte)(i & 255);
        Require(PageCrc(page, PageSize, 0x8299, 20) == 0x0c41e236u, "ID page CRC self-test failed.");
        Array.Clear(page, 0, page.Length);
        Put32(page, 0, 0x00070000);
        Put32(page, 4, 0x22832283);
        page[8] = page[9] = 11;
        // MDLL 457 gives a divisor of 469, exactly the numerator scale.
        for (int channel = 0; channel < 4; ++channel)
        {
            page[0x8e + 2 * channel] = 201;
            page[0x8f + 2 * channel] = 1;
            for (int slot = 0; slot < 4; ++slot)
            {
                int start = 0x296 + channel * 256 + slot * 16;
                Put32(page, start, (410u << 16) | 10u);
                Put32(page, start + 128, (410u << 16) | 10u);
            }
        }
        CheckWindows(page);
        ExpectInvalid(delegate { CheckedSdll(page); }); // Wrong ODT despite valid windows.
        for (int channel = 0; channel < 4; ++channel)
        {
            for (int slot = 0; slot < 4; ++slot)
            {
                for (int shift = 0; shift <= 128; shift += 128)
                {
                    int high = 0x298 + channel * 256 + slot * 16 + shift;
                    --page[high];
                    ExpectInvalid(delegate { CheckWindows(page); });
                    ++page[high];
                }
            }
        }
    }
}
