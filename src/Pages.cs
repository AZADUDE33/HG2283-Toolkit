using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Generic;

internal sealed partial class Desk
{
    void Draw()
    {
        Chrome();
        switch(tab)
        {
            case 0: Overview(); break;
            case 1: Banks(); break;
            case 2: Service(); break;
            case 3: HelpPage(); break;
            case 4: DiskList(); break;
            case 5: Details(); break;
            case 6: Versions(); break;
        }
    }
    void Metric(int x,string title,string value,string accent)
    {
        Box(x,284,189,104,Card,11,Edge);
        Label(title,x+17,299,14,Dim);
        Line(value,x+16,324,160,value.Length>9?19:26,accent,true);
    }
    void Row(int x,int y,string key,string val)
    {
        Label(key,x,y,14,Dim);
        Line(val,x+174,y,170,14,Text,true);
    }
    void EmptyPage()
    {
        Box(251,94,794,425,Card,14,Edge);
        Board(469,155);
        Line(busy?"Чтение накопителя…":"Выберите диск в списке",475,328,505,24,Text,true);
        Label(busy?"Ожидаем ответ драйвера.":"Снимок появится после чтения выбранного устройства.",446,377,15,Dim);
        ButtonAt("К накопителям",547,432,200,()=>{tab=4;Draw();},!busy,Mint,Bg);
    }
    static string Slot(byte[] slots)
    {
        int slot=slots[0]&7;
        return slot==0?"—":slot+"   ·   "+Known(Identity.Text(slots,slot*8,8));
    }
    void Overview()
    {
        if(report==null || chosen==null){EmptyPage();return;}
        byte[] smart;
        bool has=pages.TryGetValue("smart",out smart) && Health.Valid(smart);
        string[] rows=has?Health.Details(smart):null;
        bool nvme=report.Bus=="NVMe";
        var card=Box(251,91,794,173,Card,15,Edge);
        card.Background=new LinearGradientBrush(C("#172941"),C("#103638"),12);
        if(nvme)Board(675,102);
        else
        {
            Box(877,120,114,114,"#133442",16,"#315E6A");
            var icon=report.Bus.StartsWith("USB",StringComparison.OrdinalIgnoreCase)?
                "M 16,3 H 44 V 18 H 16 Z M 9,18 H 51 V 51 H 9 Z M 30,51 V 61 M 24,8 V 13 M 36,8 V 13":
                "M 9,3 H 51 L 59,38 V 56 H 1 V 38 Z M 1,38 H 59 M 42,47 H 48 M 12,47 H 21";
            Glyph(icon,904,146,Mint);
        }
        string num=report.Number>=0?"Диск "+report.Number:Number(chosen);
        Label(num.ToUpperInvariant()+"    /    "+report.Bus+(rom?"   /   ROM":chosen.Critical?"   /   СИСТЕМНЫЙ":""),277,113,13,Mint,true);
        Line(report.Model,275,138,nvme?411:575,report.Model.Length>23?23:30,Text,true);
        string sector=report.LogicalSectorSize>0?"   ·   Сектор "+report.LogicalSectorSize+" Б":"";
        Label(rom?"Сервисный режим HG2283":SizeLabel(report.Bytes)+sector,278,188,15,Text);
        Line("Версия    "+Known(report.Firmware),278,221,385,14,Dim);
        Metric(251,"Температура",report.Temperature.HasValue?report.Temperature.Value+" °C":has?rows[1].Split('\t')[1]:"—",Blue);
        if(has)
        {
            Metric(453,"Доступный резерв",smart[3]<=100?smart[3]+" %":"—",smart[3]<smart[4]?Red:Mint);
            Metric(655,"Израсходовано",rows[3].Split('\t')[1],smart[5]>=100?Gold:Text);
            Metric(856,"Наработка",rows[8].Split('\t')[1],Text);
        }
        else
        {
            Metric(453,"Поддержка TRIM",Flag(report.Trim),Text);
            Metric(655,"Прогноз отказа",Flag(report.PredictFailure),report.PredictFailure==true?Red:Text);
            Metric(856,"SMART",pages.ContainsKey("ata")?"ATA":"—",Text);
        }
        Box(251,406,794,136,Card,12,Edge);
        Label(has?"NVMe SMART":rom?"ROM  /  HG2283":"Сведения Windows",271,421,16,Text,true);
        if(has)
        {
            Badge(smart[0]==0?"Без предупреждений":"Внимание   ·   "+smart[0].ToString("X2")+"h",842,418,smart[0]==0?Mint:Gold,
                smart[0]==0?"#163833":"#3A3024",184);
            Row(272,463,"Ошибки носителя",rows[12].Split('\t')[1]);
            Row(272,496,"Включения",rows[9].Split('\t')[1]);
            Row(650,463,"Только чтение",(smart[0]&8)==0?"Флаг снят":"Да");
            Row(650,496,"Активный слот",pages.ContainsKey("slot")?Slot(pages["slot"]):"—");
        }
        else if(rom)
        {
            Label("Для чтения Flash ID нужен сервисный драйвер Phison 1.5.0.0.",272,464,15,Text);
            Label("Сведения SMART будут доступны после выхода из ROM.",272,494,14,Dim);
        }
        else
        {
            Row(272,463,"Шина",report.Bus);
            Row(272,496,"Задержка поиска",Flag(report.SeekPenalty));
            Row(650,463,"Логический сектор",report.LogicalSectorSize>0?report.LogicalSectorSize+" Б":"—");
            Row(650,496,"Атрибуты ATA",pages.ContainsKey("ata")?AtaRows().Count().ToString():"—");
        }
        ButtonAt("Другой диск",251,561,166,()=>{tab=4;Draw();});
        ButtonAt("Перечитать",429,561,156,()=>Probe(false),!demo&&!locked);
        ButtonAt(rom?"К Flash ID":"Подробнее",597,561,202,()=>{tab=rom?1:5;detailPage=0;Draw();},true,Mint,Bg);
        ButtonAt("Экспорт отчёта",811,561,234,Export);
    }
    // Manufacturer byte, not a die or firmware compatibility test.
    // https://github.com/torvalds/linux/blob/master/drivers/mtd/nand/raw/internals.h
    static string NandVendor(byte[] bytes)
    {
        int id=-1;
        for(int p=0;p<bytes.Length;p+=8)
        {
            if(bytes[p]==0 || bytes[p]==255)continue;
            if(id!=-1 && id!=bytes[p])return "Разные коды производителей";
            id=bytes[p];
        }
        switch(id)
        {
            case 0x01:return "AMD";
            case 0x04:return "Fujitsu";
            case 0x07:return "Renesas";
            case 0x20:return "STMicroelectronics";
            case 0x2c:return "Micron";
            case 0x45:return "SanDisk";
            case 0x89:return "Intel";
            case 0x8f:return "National";
            case 0x92:return "Eon";
            case 0x98:return "Kioxia / Toshiba";
            case 0x9b:return "ATO";
            case 0xad:return "SK hynix";
            case 0xc2:return "Macronix";
            case 0xc8:return "ESMT";
            case 0xec:return "Samsung";
            case 0xef:return "Winbond";
            case -1:return "Нет заполненных позиций";
            default:return "Неизвестный код 0x"+id.ToString("X2");
        }
    }
    void Banks()
    {
        bool found=fid!=null;
        bool ok=found && Matches(fid);
        string vendor=found?NandVendor(fid):"";
        Box(251,91,794,132,Card,12,Edge);
        Label("NAND   /   "+(found?fidSource:"НЕТ ДАННЫХ"),274,108,13,Dim,true);
        Line(ok?"SK hynix V7 TLC":found?vendor:"Карта банков",272,131,540,26,Text,true);
        Label(found?"CE "+(bankPage*16).ToString("00")+"    "+Code(fid,bankPage*16):"В ROM HG2283 доступно чтение. Для просмотра можно открыть файл D2/90.",274,180,15,Blue,false,0,found);
        if(found) Badge(ok?"HYV7   ·   16 CE":"Нет совпадения",851,141,ok?Mint:Gold,ok?"#163833":"#392F22",165);
        Label("Позиции Flash ID    /    "+(16*bankPage).ToString("00")+" – "+(16*bankPage+15),252,246,16,Text,true);
        for(int i=0;i<4;++i)
        {
            int index=i;
            ButtonAt((i+1).ToString(),807+i*61,239,54,()=>{bankPage=index;Draw();},found,
                i==bankPage?"#19453F":"#223145",i==bankPage?Mint:Text,33);
        }
        for(int k=0;k<16;k++)
        {
            int x=251+k%4*201,y=285+k/4*62;
            Box(x,y,190,52,Card,9,Edge);
            int at=bankPage*16+k;
            Label("CE "+at.ToString("00"),x+12,y+7,12,Dim,true,0,true);
            bool active=found && fid[at*8]!=0 && fid[at*8]!=255;
            Label(found?Code(fid,at):"—",x+12,y+25,12,active?(ok?Mint:Gold):Dim,false,0,true);
        }
        ButtonAt("Считать из ROM",251,561,197,()=>Probe(true),rom&&live&&!demo&&fid==null&&chosen.Miniport,Mint,Bg);
        ButtonAt("Открыть файл .bin",460,561,204,OpenFlash,!live&&!demo);
        ButtonAt("Очистить сеанс",676,561,176,Reset,!demo);
        ButtonAt("Экспорт ID",864,561,181,SaveFlash,found&&!demo);
    }
    void Step(int i,string title,string detail,string action,Action click,bool enabled,bool done)
    {
        int y=213+96*i;
        Box(251,y,794,83,Card,11,Edge);
        Box(268,y+22,38,38,done?"#184039":"#203047",9);
        Label(done?"✓":"0"+(i+1),done?280:278,y+31,16,done?Mint:Blue,true);
        Label(title,322,y+14,16,Text,true);
        Label(detail,322,y+42,13,Dim,false,500);
        ButtonAt(action,839,y+21,186,click,enabled);
    }
    void Service()
    {
        Box(251,91,794,104,"#302525",12,"#563638");
        Label("Экспериментальный режим F1   /   Все данные будут уничтожены",272,106,17,Red,true);
        Label("Только P320 1024 ГБ с APF1M3R1 и HYV7. Возможны полный отказ SSD и сброс счётчиков SMART.\nЕсли накопитель уже работает или нужны файлы, остановитесь.",272,139,14,Text);
        Step(0,"Пакет HG2283 MPTool HYV7",bin==null?"Укажите Bin\\APF1M3R0.bin из версии 1.3.4. Нужна и PCIe_MPAPI.dll.":"Образ и DLL совпали по SHA-256. Пакет не запускается.",
            "Проверить пакет",Package,true,bin!=null);
        Step(1,"Заводские данные Patriot",profile==null?"В R1 сохраните профиль на вкладке «Прошивка». Затем выберите ROM.":"Загружен профиль P320 1024 ГБ   ·   S/N …"+profile.Serial.Substring(15),
            "Открыть профиль",LoadIdentity,!demo&&rom&&live,profile!=null);
        bool ready=CanRunF1;
        Step(2,"Проверка ROM и памяти",ready?"16 CE совпали с профилем SK hynix V7.":"Сначала прочитайте SSD в ROM, затем Flash ID. Нужен Phison 1.5.0.0.",
            ready?"Показать ID":rom?"К Flash ID":"Выбрать диск",()=>{tab=rom?1:4; Draw();},!demo,ready);
        bool enabled=ready&&!demo&&profile!=null&&profile.Location==slotPath&&bin!=null;
        Label(ready&&profile!=null&&profile.Location!=slotPath?"Другой слот PCIe. Прошивка заблокирована.":demo?"В демо команды SSD заблокированы.":"Стирание потребует отдельного подтверждения.",253,571,14,Dim);
        ButtonAt("Загрузить APB в ОЗУ",808,561,237,Launch,enabled,Red,Bg);
    }
    void HelpPage()
    {
        string[] topics={"01    Выбор диска","02    SMART и USB","03    Flash ID и сервисный режим F1","04    После передачи"};
        string[] details={
            "Список строится по сведениям Windows. Нажмите «Прочитать» в строке нужного устройства. После переподключения обновите список. При смене диска программа очищает результаты прошлой диагностики.",
            "Доступные показатели зависят от драйвера. Прочерк означает, что данных нет. USB-корпус может передать только свою модель и версию. Экспорт отчёта не включает путь к устройству или серийный номер.",
            "Живой Flash ID и F1 доступны только для HG2283. При APF1M3R1 сохраните профиль P320 на другом диске. F1 уничтожит данные и может вывести SSD из строя. Работайте с обесточенной платой.",
            "Дождитесь завершения. Полностью выключите ПК, затем включите в обычном режиме. Проверьте APF1M3R0, размер, SMART и запись отдельно. Храните резервные копии на другом диске."};
        for(int i=0;i<4;i++)
        {
            int y=91+128*i;
            Box(251,y,794,114,Card,11,Edge);
            Label(topics[i],273,y+12,16,Mint,true);
            Label(details[i],273,y+43,14,Text,false,748);
        }
    }
}
