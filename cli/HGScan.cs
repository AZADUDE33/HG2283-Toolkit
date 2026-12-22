using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

[assembly: AssemblyTitle("HGScan")]
[assembly: AssemblyProduct("HG2283 Toolkit")]
[assembly: AssemblyDescription("Read-only Windows disk diagnostics")]
[assembly: AssemblyVersion("1.1.0.0")]

internal static class HGScan
{
    private static string Clean(string value)
    {
        // Device strings may be provided by a USB bridge. Do not let device
        // text inject terminal control sequences, newlines or raw PnP paths.
        if (String.IsNullOrWhiteSpace(value) || value.IndexOf('\\') >= 0) return "—";
        value = value.Trim();
        for (int i = 0; i < value.Length; ++i)
            if (Char.IsControl(value[i]) || Char.GetUnicodeCategory(value[i]) == UnicodeCategory.Format)
                return "—";
        return value;
    }

    private static void Help(TextWriter output)
    {
        output.WriteLine("HGScan  ·  Диагностика дисков Windows");
        output.WriteLine("  HGScan --list         Список устройств без чтения SMART");
        output.WriteLine("  HGScan --disk N       Номер диска Windows из списка");
        output.WriteLine("  HGScan --id XXXXXXXX  Код устройства из списка");
        output.WriteLine("  HGScan --demo         Пример отчёта без доступа к дискам");
        output.WriteLine("  HGScan --self-test    Автономная проверка");
    }

    private static bool Option(string value, string expected)
    {
        return String.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static void PrintReport(TextWriter output, DiskReport report)
    {
        output.WriteLine("Модель          {0}", Clean(report.Model));
        if (report.Number >= 0) output.WriteLine("Диск Windows    {0}", report.Number);
        output.WriteLine("Подключение     {0}", Clean(report.Bus));
        output.WriteLine("Прошивка        {0}", Clean(report.Firmware));
        if (report.Bytes != 0)
            output.WriteLine(String.Format(CultureInfo.GetCultureInfo("ru-RU"),
                "Объём           {0:N2} ГиБ  ({1:N0} Б)", report.Bytes / 1073741824.0, report.Bytes));
        else output.WriteLine("Объём           —");
        if (report.LogicalSectorSize != 0)
            output.WriteLine("Размер сектора  {0} Б", report.LogicalSectorSize);
        if (report.Trim.HasValue)
            output.WriteLine("TRIM            {0}", report.Trim.Value ? "включён" : "выключен");
        if (report.PredictFailure.HasValue)
            output.WriteLine("Прогноз отказа  {0}", report.PredictFailure.Value ? "получено предупреждение" : "нет предупреждения");

        byte[] slots;
        if (report.Pages != null && report.Pages.TryGetValue("slot", out slots) && slots.Length == 512)
            output.WriteLine("Активный слот   {0}", slots[0] & 7);
        byte[] smart;
        if (report.Pages != null && report.Pages.TryGetValue("smart", out smart) && Health.Valid(smart))
        {
            output.WriteLine();
            output.WriteLine("NVMe SMART  ·  {0}", Health.Warnings(smart[0]));
            foreach (string row in Health.Details(smart))
            {
                int split = row.IndexOf('\t');
                output.WriteLine("{0,-29}{1}", row.Substring(0, split), row.Substring(split + 1));
            }
        }
        else
        {
            if (report.Temperature.HasValue)
                output.WriteLine("Температура     {0} °C", report.Temperature.Value);
            byte[] ata;
            if (report.Pages != null && report.Pages.TryGetValue("ata", out ata) && ata.Length == 512)
            {
                // DiskReader has checked the ATA table checksum and layout.
                // https://www.smartmontools.org/static/doxygen/structata__smart__attribute.html
                output.WriteLine();
                output.WriteLine("ATA SMART  ·  Значения зависят от производителя");
                output.WriteLine("ID     Текущее     Худшее");
                for (int pos = 2; pos < 362; pos += 12)
                    if (ata[pos] != 0)
                        output.WriteLine("{0:X2}     {1,7}     {2,6}", ata[pos], ata[pos + 3], ata[pos + 4]);
            }
            else if (String.IsNullOrWhiteSpace(report.Note))
                output.WriteLine("Страница SMART недоступна.");
        }
        if (!String.IsNullOrWhiteSpace(report.Note)) output.WriteLine(Clean(report.Note));
    }

    private static DiskReport Demo()
    {
        var report = new DiskReport {
            Model = "Демо SSD 1 ТБ", Firmware = "DEMO", Bus = "NVMe", Bytes = 1000000000000UL
        };
        var page = new byte[512];
        page[1] = 54;
        page[2] = 1;
        page[3] = 100;
        page[4] = 10;
        page[5] = 7;
        BitConverter.GetBytes(23437500).CopyTo(page, 32);
        BitConverter.GetBytes(15625000).CopyTo(page, 48);
        BitConverter.GetBytes(82015060).CopyTo(page, 64);
        BitConverter.GetBytes(35150000).CopyTo(page, 80);
        BitConverter.GetBytes(333).CopyTo(page, 96);
        BitConverter.GetBytes(230).CopyTo(page, 112);
        BitConverter.GetBytes(1800).CopyTo(page, 128);
        page[144] = 2;
        report.Pages.Add("smart", page);
        return report;
    }

    private static void PrintList(TextWriter output, DiskChoice[] disks)
    {
        output.WriteLine("Диск    Код         Шина         Модель");
        foreach (DiskChoice disk in disks)
        {
            string label = disk.Blocked ? "  [защищён]" : disk.Rom ? "  [ROM]" :
                           disk.Critical ? "  [системный]" : "";
            output.WriteLine("{0,-8}{1,-12}{2,-13}{3}{4}",
                disk.Number < 0 ? "—" : disk.Number.ToString(CultureInfo.InvariantCulture),
                disk.Blocked || disk.Rom ? "—" : disk.Alias, Clean(disk.Bus), Clean(disk.Name), label);
        }
        if (disks.Length == 0) output.WriteLine("Нет доступных устройств.");
        else output.WriteLine("Выбор по номеру   HGScan --disk N     или по коду   HGScan --id XXXXXXXX");
    }

    private static bool IsId(string value)
    {
        uint ignored;
        return value != null && value.Length == 8 &&
            UInt32.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ignored);
    }

    private static DiskChoice Match(DiskChoice[] disks, int number, string alias)
    {
        DiskChoice selected = null;
        foreach (DiskChoice disk in disks)
        {
            if (alias == null ? number < 0 || number != disk.Number : !Option(disk.Alias, alias))
                continue;
            if (selected != null || disk.Blocked || disk.Rom || DiskInventory.IsProtected(disk.Name) ||
                DiskInventory.IsProtected(disk.Path)) return null;
            selected = disk;
        }
        return selected;
    }

    private static void SelfTest()
    {
        DiskInventory.SelfTest();
        DiskReader.SelfTest();
        Health.SelfTest();
        var first = new DiskChoice { Name = "Demo", Key = "synthetic-A", Number = 8 };
        var second = new DiskChoice { Name = "Demo", Key = "synthetic-B" };
        var disks = new[] { first, second };
        if (Match(disks, 8, null) != first || Match(disks, -1, null) != null ||
            Match(disks, -1, second.Alias.ToLowerInvariant()) != second ||
            !IsId(first.Alias) || IsId("A12") || IsId("1234567G") ||
            Clean("x\nattack") != "—" || Clean(@"\\?\SCSI#private") != "—")
            throw new InvalidDataException();
        second.Key = first.Key;
        second.Number = first.Number;
        if (Match(disks, 8, null) != null || Match(disks, -1, first.Alias) != null)
            throw new InvalidDataException();
        second.Number = -1;
        first.Rom = true;
        if (Match(disks, 8, null) != null) throw new InvalidDataException();
        first.Rom = false;
        first.Blocked = true;
        if (Match(disks, 8, null) != null) throw new InvalidDataException();
        first.Blocked = false;
        first.Name = "WD_BLACK";
        if (Match(disks, 8, null) != null) throw new InvalidDataException();
        PrintReport(TextWriter.Null, Demo());
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0 || (args.Length == 1 && Option(args[0], "--list")))
        {
            PrintList(Console.Out, DiskInventory.List());
            return 0;
        }
        if (args.Length == 1)
        {
            if (Option(args[0], "--demo"))
            {
                Console.WriteLine("ДЕМО  ·  Данные смоделированы");
                PrintReport(Console.Out, Demo());
                return 0;
            }
            if (Option(args[0], "--self-test"))
            {
                SelfTest();
                Console.WriteLine("Автономные проверки пройдены.");
                return 0;
            }
            if (Option(args[0], "--help") || Option(args[0], "-h") || args[0] == "/?")
            {
                Help(Console.Out);
                return 0;
            }
        }
        int number = -1;
        string alias = null;
        if (args.Length == 2 && Option(args[0], "--id") && IsId(args[1]))
            alias = args[1];
        else if (args.Length != 2 || !Option(args[0], "--disk") ||
            !Int32.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out number))
        {
            Help(Console.Error);
            return 2;
        }
        var selected = Match(DiskInventory.List(), number, alias);
        if (selected == null)
        {
            Console.Error.WriteLine("Нет однозначного совпадения или доступ запрещён. Проверьте HGScan --list.");
            return 3;
        }
        DiskReport report = DiskReader.Read(selected);
        if (number >= 0 && number != report.Number)
        {
            Console.Error.WriteLine("Номер диска не подтверждён. Повторите HGScan --list и выберите диск по коду.");
            return 3;
        }
        PrintReport(Console.Out, report);
        return 0;
    }

    private static int Main(string[] args)
    {
        try
        {
            // Keep the console's code page. Redirected reports are UTF-8.
            if (Console.IsOutputRedirected)
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
            if (Console.IsErrorRedirected)
                Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
            return Run(args);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Console.Error.WriteLine("Не удалось прочитать диск. Код Windows {0}.", e.NativeErrorCode);
        }
        catch (Exception)
        {
            // Native and provider exceptions may contain a full instance path.
            if (args.Length == 1 && Option(args[0], "--self-test"))
                Console.Error.WriteLine("Ошибка автономной проверки HGScan.");
            else Console.Error.WriteLine("Проверка прервана. Проверьте подключение устройства и повторите HGScan --list.");
        }
        return 1;
    }
}
