using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

// One F1 session. No raw-disk selector, generic command UI, resume or retry.
internal sealed class Recovery
{
    private readonly Action<string, int> report;
    private readonly Func<int, bool> confirm;
    private readonly Action<int> delay;
    private Func<byte[], byte[]> transfer;
    private bool used;

    internal Recovery(Action<string, int> progress, Func<int, bool> consent, Action<int> wait)
    {
        report = progress;
        confirm = consent;
        delay = wait;
    }

    private byte[] Send(byte[] packet, bool ram)
    {
        transfer(FactoryPackets.Prepare(ram));
        return transfer(packet);
    }

    private byte[] Read(string name)
    {
        return Send(FactoryPackets.Read(name), false);
    }

    private byte[] Quick(string name)
    {
        return Send(FactoryPackets.Read(name, true), true);
    }

    private void Poll(bool erase)
    {
        var clock = Stopwatch.StartNew();
        int pct = -1;
        for (int i = 0; i <= 1800 && clock.Elapsed.TotalMinutes < 30; i++)
        {
            pct = Qualification.Progress(Read("status"), erase, pct);
            report((erase ? "Стирание NAND" : "Preformat") + "  ·  " + pct + "%",
                   (erase ? 35 : 60) + pct / 5);
            if (pct == 100) return;
            delay(1000);
        }
        throw new TimeoutException("Истекло время ожидания статуса F1.");
    }

    internal void Run(string bin, Identity identity, byte[] liveFid)
    {
        Qualification.Fid(liveFid);
        var image = Firmware.Inspect(bin);
        var api = InfoBlock.LoadApi(bin);
        PatriotPort.WithRom(identity.Location, send => Execute(send, identity, image, api));
    }

    internal void Execute(Func<byte[], byte[]> send, Identity id, byte[] image, byte[] api)
    {
        if (used) throw new InvalidOperationException("Сеанс завершён.");
        used = true;
        transfer = send;
        byte[] burner = Firmware.Burner(image);
        report("Проверка ROM и Flash ID", 3);
        var rom = Quick("info");
        Qualification.Rom(rom);
        Qualification.Fid(Read("fid"));

        for (int i = 0; i < 2; ++i) Send(FactoryPackets.Register(i), true);
        for (int i = 0; i < 12; ++i)
        {
            report("Загрузка APB в память  ·  " + (i + 1) + " / 12", 5 + i);
            Send(FactoryPackets.RamPart(burner, i), true);
        }
        Send(FactoryPackets.StartRam(), true);
        report("Ожидание APB1M3R0", 18);
        delay(10000);
        var apb = Quick("info");
        Qualification.Apb(rom, apb);
        Qualification.Fid(Read("fid"));
        report("Калибровка SDLL и параметры платы", 23);
        byte[] window = Read("window");
        Firmware.ValidateSdll(window, apb);
        var fields = Qualification.Fields(name =>
            name.StartsWith("bank", StringComparison.Ordinal) ? Read(name) : Quick(name));
        var counts = Read("counts");
        var list = Read("list");
        if (counts.Length != 512 || list.Length != 4096 || !counts.SequenceEqual(list.Take(512)) ||
            !counts.Take(128).Any(b => b > 0 && b != 255) || counts.Skip(128).Any(b => b != 255))
            throw new InvalidDataException("Не удалось сверить исходные списки дефектов.");
        // Build all payloads before the first destructive operation.
        var stream = Firmware.BuildStream(image, window);
        var pair = InfoBlock.Build(api, id.Controller, id.Namespace, window, fields);
        var preformat = FactoryPackets.Preformat(pair);
        var parts = Enumerable.Range(0, 16).Select(i => FactoryPackets.FirmwarePart(stream, i)).ToArray();
        report("Профиль HYV7 проверен. Ожидание подтверждения", 30);
        if (!confirm(0)) throw new OperationCanceledException("Отмена до стирания. APB остался в ОЗУ.");
        CheckBoard(rom, apb, Read("info"));
        Qualification.Fid(Read("fid"));
        if (!counts.SequenceEqual(Read("counts"))) throw new InvalidDataException("Список дефектов изменился.");
        report("Запуск стирания NAND", 35);
        Send(FactoryPackets.Erase(), false);
        Poll(true);

        report("Сверка дефектов 16 CE и 64 плоскостей", 56);
        CheckBoard(rom, apb, Read("info"));
        var post = Read("counts");
        var criteria = Read("criteria");
        var plane = Read("plane");
        int maximum = Qualification.Scan(post, criteria, plane);
        if (maximum > 60)
        {
            if (maximum > 64 || !confirm(maximum))
                throw new OperationCanceledException("Диск уже стёрт. Превышен предел ранних дефектов.");
            CheckBoard(rom, apb, Read("info"));
            Qualification.Fid(Read("fid"));
            if (!post.SequenceEqual(Read("counts")) || !criteria.SequenceEqual(Read("criteria")) ||
                !plane.SequenceEqual(Read("plane")))
                throw new InvalidDataException("Список дефектов изменился после проверки.");
        }
        CheckBoard(rom, apb, Read("info"));
        report("Запуск Preformat", 60);
        Send(preformat, false);
        Poll(false);
        for (int i = 0; i < parts.Length; ++i)
        {
            report("Запись APF1M3R0  ·  " + (i + 1) + " / 16", 81 + i);
            Send(parts[i], false);
        }
        report("Все части приняты. Ожидание завершения", 98);
        delay(12000);
        report("Передача окончена. После выключения и включения проверьте версию и SMART.", 100);
    }

    private static void CheckBoard(byte[] rom, byte[] apb, byte[] current)
    {
        Qualification.Apb(rom, current);
        if (!apb.Take(32).SequenceEqual(current.Take(32)) ||
            !apb.Skip(116).Take(8).SequenceEqual(current.Skip(116).Take(8)))
            throw new InvalidDataException("Плата или геометрия NAND изменилась.");
    }
}
