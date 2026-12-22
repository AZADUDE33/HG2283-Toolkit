using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;

// NVMe SMART / Health Information, log page 02h. Never interpret ATA SMART here.
// NVM Express Base 2.3, Figure 210
// https://nvmexpress.org/wp-content/uploads/NVM-Express-Base-Specification-Revision-2.3-2025.08.01-Ratified.pdf#page=238
// https://learn.microsoft.com/en-us/windows/win32/api/nvme/ns-nvme-nvme_health_info_log
internal static class Health
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    internal static bool Valid(byte[] smart)
    {
        if (smart == null || smart.Length != 512) return false;
        // Empty or constant-filled replies from unsupported drivers are not a
        // healthy drive. Ignore padding and unknown extensions in this check.
        for (int i = 1; i < 216; ++i)
            if (smart[i] != smart[0]) return true;
        return false;
    }

    internal static string Warnings(byte flags)
    {
        if (flags == 0) return "Нет активных предупреждений";
        var items = new List<string>(8);
        if ((flags & 1) != 0) items.Add("резерв ниже порога");
        if ((flags & 2) != 0) items.Add("температура вне нормы");
        if ((flags & 4) != 0) items.Add("снижена надёжность");
        if ((flags & 8) != 0) items.Add("только чтение");
        if ((flags & 16) != 0) items.Add("сбой защиты кэша");
        if ((flags & 32) != 0) items.Add("ошибка PMR");
        if ((flags & 64) != 0) items.Add("сбой профиля NVMe");
        if ((flags & 128) != 0) items.Add("неизвестный флаг 0x80");
        return String.Join(", ", items);
    }

    private static BigInteger Read128(byte[] smart, int offset)
    {
        // A trailing zero sign byte keeps counters >= 2^127 positive.
        var data = new byte[17];
        Buffer.BlockCopy(smart, offset, data, 0, 16);
        return new BigInteger(data);
    }

    internal static string Count(byte[] smart, int offset)
    {
        if (!Valid(smart)) throw new InvalidDataException("Повреждена страница NVMe SMART.");
        if (offset < 32 || offset > 176 || offset % 16 != 0)
            throw new ArgumentOutOfRangeException("offset");
        return Read128(smart, offset).ToString(CultureInfo.InvariantCulture);
    }

    private static string Compact(BigInteger n)
    {
        return n > 999999999999L ? n.ToString("0.000E+0", Ru) : n.ToString("N0", Ru);
    }

    private static string Volume(BigInteger units)
    {
        // Counters round up to thousands of 512-byte units, even for 4K LBAs.
        // Zero in these two fields specifically indicates unreported traffic.
        if (units.IsZero) return "—";
        BigInteger bytes = units * 512000;
        if (bytes < 1000000) return "< 1 МБ";
        if (bytes < 1000000000) return ((double)bytes / 1e6).ToString("N2", Ru) + " МБ";
        if (bytes < 1000000000000L) return ((double)bytes / 1e9).ToString("N2", Ru) + " ГБ";
        double tb = (double)bytes / 1e12;
        return tb.ToString(tb < 1e9 ? "N2" : "0.000E+0", Ru) + " ТБ";
    }

    private static string Spare(byte value)
    {
        return value <= 100 ? value.ToString(Ru) + " %" : "—";
    }

    internal static string[] Details(byte[] smart)
    {
        if (!Valid(smart)) throw new InvalidDataException("Повреждена страница NVMe SMART.");
        int k = BitConverter.ToUInt16(smart, 1);
        string temp = k == 0 || k == 65535 ? "—" : (k - 273).ToString(Ru) + " °C";
        string used = smart[5] == 255 ? "≥ 255 %" : smart[5].ToString(Ru) + " %";
        // These two times are raw minutes. The controller may report zero
        // when the corresponding temperature thresholds are unavailable.
        return new[] {
            "Флаги предупреждений\t0x" + smart[0].ToString("X2"),
            "Температура\t" + temp,
            "Резерв / порог\t" + Spare(smart[3]) + " / " + Spare(smart[4]),
            "Ресурс израсходован\t" + used,
            "Прочитано\t" + Volume(Read128(smart, 32)),
            "Записано\t" + Volume(Read128(smart, 48)),
            "Команды чтения\t" + Compact(Read128(smart, 64)),
            "Команды записи\t" + Compact(Read128(smart, 80)),
            "Наработка\t" + Compact(Read128(smart, 128)) + " ч",
            "Включения\t" + Compact(Read128(smart, 112)),
            "Аварийные отключения\t" + Compact(Read128(smart, 144)),
            "Контроллер занят\t" + Compact(Read128(smart, 96)) + " мин",
            "Ошибки целостности\t" + Compact(Read128(smart, 160)),
            "Записи в журнале ошибок\t" + Compact(Read128(smart, 176)),
            "Высокая температура\t" + BitConverter.ToUInt32(smart, 192).ToString("N0", Ru) + " мин",
            "Критическая температура\t" + BitConverter.ToUInt32(smart, 196).ToString("N0", Ru) + " мин"
        };
    }

    internal static void SelfTest()
    {
        var page = new byte[512];
        if (Valid(null) || Valid(new byte[511]) || Valid(new byte[513]) || Valid(page))
            throw new InvalidOperationException("Invalid NVMe SMART reply accepted.");
        for (int i = 0; i < page.Length; ++i) page[i] = 255;
        if (Valid(page)) throw new InvalidOperationException("Blank NVMe SMART reply accepted.");
        Array.Clear(page, 0, page.Length);
        page[0] = 9;
        page[1] = 52;
        page[2] = 1;
        page[3] = 100;
        page[4] = 10;
        page[5] = 255;
        BitConverter.GetBytes(1953125).CopyTo(page, 32); // Exactly one decimal TB.
        page[143] = 128;
        page[144] = 3;
        page[192] = 7;
        page[196] = 17;
        string[] rows = Details(page);
        if (rows.Length != 16 || !rows[1].EndsWith("\t35 °C") || !rows[3].EndsWith("\t≥ 255 %") ||
            !rows[4].EndsWith("\t1,00 ТБ") || !rows[5].EndsWith("\t—") || !rows[10].EndsWith("\t3") ||
            !rows[14].EndsWith("\t7 мин") || !rows[15].EndsWith("\t17 мин") ||
            Count(page, 128) != "170141183460469231731687303715884105728" ||
            Warnings(9) != "резерв ниже порога, только чтение" || !Warnings(128).Contains("0x80"))
            throw new InvalidOperationException("NVMe SMART decoding failed.");
    }
}
