using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

// A private, local snapshot captured in normal mode before entering ROM.
// The PCI path identifies a slot, not a physical chip. The operator must
// independently check the label and keep the same SSD in the same slot.
internal sealed class Identity
{
    internal readonly byte[] Controller, Namespace;
    internal readonly string Location;
    internal const ulong Sectors = 2000409264UL;
    private static readonly byte[] Purpose = Encoding.ASCII.GetBytes("HG2283 / P320 / profile v1");
    internal string Serial { get { return Text(Controller, 4, 20); } }
    internal static string Text(byte[] b, int offset, int count)
    {
        return Encoding.ASCII.GetString(b, offset, count).TrimEnd(' ', '\0');
    }

    internal Identity(byte[] c, byte[] n, string location)
    {
        if (c == null || n == null || c.Length != 4096 || n.Length != 4096 ||
            String.IsNullOrWhiteSpace(location) || location.Length > 1024 ||
            BitConverter.ToUInt32(c, 0) != 0x1ed01ed0 ||
            Text(c, 24, 40) != "Patriot M.2 P320 1024GB" || Text(c, 64, 8) != "APF1M3R1" ||
            !Regex.IsMatch(Encoding.ASCII.GetString(c, 4, 20), @"\AP320[A-Z0-9]{15} \z") ||
            BitConverter.ToUInt64(n, 0) != Sectors || BitConverter.ToUInt64(n, 8) != Sectors ||
            n[26] != 0 || n[130] != 9 || n[128] != 0 || n[129] != 0 ||
            c[73] != 0xbf || c[74] != 0x3e || c[75] != 0x2c ||
            n[120] != c[75] || n[121] != c[74] || n[122] != c[73] ||
            !n.Skip(120).Take(8).SequenceEqual(n.Skip(104).Take(8)) ||
            !n.Skip(123).Take(5).Any(v => v != 0 && v != 255))
            throw new InvalidDataException("Нужен исходный P320 1024 ГБ APF1M3R1 с заводским S/N, EUI и LBA 512 Б.");
        Controller = (byte[])c.Clone();
        Namespace = (byte[])n.Clone();
        Location = location;
    }

    internal bool VerifyRestored(byte[] c, byte[] ns, byte[] slots, string slotPath)
    {
        return Location == slotPath && c.Length == 4096 && ns.Length == 4096 && slots.Length == 512 &&
            Controller.Take(64).SequenceEqual(c.Take(64)) && Text(c, 64, 8) == "APF1M3R0" &&
            (slots[0] & 0x77) == 1 && Text(slots, 8, 8) == "APF1M3R0" &&
            Namespace.Take(16).SequenceEqual(ns.Take(16)) && ns[26] == 0 && ns[130] == 9 &&
            Namespace.Skip(120).Take(8).SequenceEqual(ns.Skip(120).Take(8));
    }

    internal void Save(string path)
    {
        using (var bytes = new MemoryStream())
        using (var writer = new BinaryWriter(bytes))
        {
            writer.Write(Location);
            writer.Write(Controller);
            writer.Write(Namespace);
            writer.Flush();
            var encrypted = ProtectedData.Protect(bytes.ToArray(), Purpose, DataProtectionScope.CurrentUser);
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                file.Write(encrypted, 0, encrypted.Length);
        }
    }

    internal static Identity Load(string path)
    {
        if (new FileInfo(path).Length > 16384) throw new InvalidDataException("Размер профиля не совпал.");
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Purpose, DataProtectionScope.CurrentUser);
        try
        {
            using (var reader = new BinaryReader(new MemoryStream(plain)))
            {
                string location = reader.ReadString();
                if (reader.BaseStream.Length - reader.BaseStream.Position != 8192)
                    throw new InvalidDataException("Профиль повреждён.");
                return new Identity(reader.ReadBytes(4096), reader.ReadBytes(4096), location);
            }
        }
        finally { Array.Clear(plain, 0, plain.Length); }
    }
}
