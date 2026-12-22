using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

internal sealed partial class Desk
{
    DiskChoice[] choices=new DiskChoice[0];
    DiskChoice chosen;
    DiskReport report;
    int listPage, detailPage, bankPage;

    bool CanProfile { get {
        return !demo && live && !rom && chosen!=null && chosen.Patriot && !chosen.Blocked &&
            !String.IsNullOrEmpty(slotPath) && pages.ContainsKey("controller") &&
            pages.ContainsKey("ns") && (report.Firmware=="APF1M3R1" || pages.ContainsKey("slot")) &&
            Identity.Text(pages["controller"],24,40)=="Patriot M.2 P320 1024GB";
    } }
    bool CanRunF1 { get {
        return !demo && !locked && live && rom && chosen!=null && chosen.Patriot && chosen.Rom &&
            chosen.Miniport && !chosen.Blocked && !chosen.Critical && chosen.Location==slotPath &&
            !String.IsNullOrEmpty(slotPath) && fidSource=="ROM" && fid!=null && Matches(fid);
    } }
    static string Number(DiskChoice d) { return d.Number>=0?"Диск "+d.Number:"#"+d.Alias; }
    static string Caption(DiskChoice d) { return Number(d)+"  ·  "+d.Name; }
    static string SizeLabel(ulong amount)
    {
        if(amount==0)return "—";
        if(amount<1048576)return amount+" Б";
        if(amount<1073741824)return (amount/1048576.0).ToString("0.##")+" МиБ";
        return (amount/1073741824.0).ToString("N2")+" ГиБ";
    }
    static string Flag(bool? b) { return !b.HasValue?"—":b.Value?"Да":"Нет"; }
    static string Known(string s) { return String.IsNullOrWhiteSpace(s)?"—":s; }
    static DiskReport NativeReport(DiskChoice selection,Dictionary<string,byte[]> data)
    {
        var c=data["controller"];
        var result=new DiskReport {Pages=data, Number=selection.Number, Bus="NVMe",
            Model=Identity.Text(c,24,40),Firmware=Identity.Text(c,64,8)};
        byte[] smart;
        if(data.TryGetValue("smart",out smart) && !Health.Valid(smart))
        {
            data.Remove("smart");
            result.Note="Драйвер вернул пустую или повреждённую страницу SMART.";
        }
        if(data.ContainsKey("ns"))
        {
            byte[] ns=data["ns"];
            int offset=128+4*(ns[26]&15);
            int shift=ns[offset+2];
            if(shift>=9 && shift<=16)
            {
                result.LogicalSectorSize=1<<shift;
                result.Bytes=checked(BitConverter.ToUInt64(ns,0)*(ulong)result.LogicalSectorSize);
            }
        }
        return result;
    }

    void RefreshDisks()
    {
        if(demo || locked || busy)return;
        listPage=0;tab=4;bin=null;
        ClearState();
        choices=new DiskChoice[0];
        DiskChoice[] next=null;
        Work("Получение списка устройств Windows…",()=>next=DiskInventory.List(),delegate{
            choices=next;
            Notice("Устройств в Windows  ·  "+choices.Length+"      Только выбранный диск получит запрос диагностики.");
        });
    }

    void SelectDisk(DiskChoice disk)
    {
        if(locked || busy || disk==null || disk.Blocked || !choices.Contains(disk))return;
        bool sample=demo;
        ClearState();demo=sample;chosen=disk;tab=0;
        if(sample)
        {
            report=Samples.Load(disk);pages=report.Pages;
            if(disk.Patriot){fid=Samples.Flash();fidSource="ДЕМО";}
            Notice("Демо   ·   Данные смоделированы. Все команды накопителей отключены.",Gold);
            return;
        }
        Probe(false);
    }

    void DiskList()
    {
        Label(demo?"Учебные примеры   /   без подключения":"Выберите устройство для диагностики",252,83,16,Text,true);
        ButtonAt("Обновить список",866,79,179,RefreshDisks,!demo&&!locked,Mint,Bg,38);
        Label("Windows PnP   ·   "+choices.Length+" устр.",253,111,13,Dim);
        if(choices.Length==0)
        {
            Box(251,154,794,362,Card,13,Edge);
            Board(467,193);
            Label(busy?"Поиск устройств…":"Список пуст",481,361,21,Text,true);
            Label(busy?"Читаем сведения Windows.":"Проверьте подключение и обновите список.",409,404,16,Dim);
            return;
        }
        int count=Math.Min(4,choices.Length-4*listPage);
        for(int i=0;i<count;i++)
        {
            var disk=choices[4*listPage+i];
            int y=151+96*i;
            bool selected=disk==chosen;
            string accent=disk.Blocked?Gold:selected?Mint:Blue;
            Box(251,y,794,84,selected?"#142D36":Card,12,selected?"#30776B":Edge);
            Box(270,y+19,46,46,selected?"#1A433F":"#1B3049",10);
            Glyph(Known(disk.Bus).StartsWith("USB",StringComparison.OrdinalIgnoreCase)?
                "M 6,1 H 16 V 7 H 6 Z M 4,7 H 18 V 18 H 4 Z M 11,18 V 22 M 9,3 V 4 M 13,3 V 4":
                "M 3,2 H 19 L 22,13 V 19 H 0 V 13 Z M 0,13 H 22 M 16,16 H 18",282,y+31,accent);
            Line(disk.Name,332,y+14,390,17,Text,true);
            string role=disk.Blocked?"Исключён":disk.Rom?"Сервисный ROM":disk.Critical?"Системный":disk.Patriot?"Профиль P320":"Только чтение";
            Line(Number(disk)+"    /    "+role,333,y+46,389,13,disk.Blocked?Gold:Dim);
            Line(Known(disk.Bus),726,y+31,119,14,accent,true);
            ButtonAt(disk.Blocked?"Заблокирован":demo?"Открыть":"Прочитать",858,y+22,165,()=>SelectDisk(disk),
                     !locked&&!disk.Blocked,selected?"#21493F":"#243650",selected?Mint:Text);
        }
        Label(demo?"Попробуйте режимы NVMe, SATA и USB на примерах.":"Чтобы увидеть изменения после подключения, обновите список.",252,558,13,Dim,false,515);
        int last=(choices.Length-1)/4;
        if(last>0)
        {
            ButtonAt("‹",818,552,56,delegate{--listPage;Draw();},listPage>0);
            Label((listPage+1)+" / "+(last+1),910,561,15,Text,true);
            ButtonAt("›",989,552,56,delegate{++listPage;Draw();},listPage<last);
        }
    }

    void WriteReport(TextWriter writer)
    {
        writer.WriteLine("HG2283 Toolkit 1.1 | "+(demo?"DEMO":rom?"ROM":"Windows"));
        writer.WriteLine("Модель = "+Known(report.Model));
        writer.WriteLine("Интерфейс = "+Known(report.Bus));
        writer.WriteLine("Прошивка = "+Known(report.Firmware));
        writer.WriteLine("Объём в байтах = "+(report.Bytes>0?report.Bytes.ToString():"—"));
        writer.WriteLine("Размер сектора = "+(report.LogicalSectorSize>0?report.LogicalSectorSize.ToString():"—"));
        writer.WriteLine("TRIM = "+Flag(report.Trim));
        writer.WriteLine("Прогноз отказа Windows = "+Flag(report.PredictFailure));
        if(pages.ContainsKey("smart") && Health.Valid(pages["smart"]))
        {
            var s=pages["smart"];
            writer.WriteLine(Health.Warnings(s[0]));
            foreach(string line in Health.Details(s))writer.WriteLine(line.Replace("\t"," = "));
            for(int i=32;i<=176;i+=16)writer.WriteLine("NVMe["+i+"] = "+Health.Count(s,i));
        }
        else if(report.Temperature.HasValue)writer.WriteLine("Температура °C = "+report.Temperature.Value);
        foreach(var row in AtaRows())writer.WriteLine(row);
        foreach(var row in Slots())writer.WriteLine(row);
    }
}
