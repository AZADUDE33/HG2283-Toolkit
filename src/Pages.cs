using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Numerics;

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
        }
    }
    void Metric(int x,string title,string value,string accent)
    {
        Box(x,284,189,104,Card,11,Edge);
        Label(title,x+17,299,14,Dim);
        Label(value,x+16,324,value.Length>9?20:27,accent,true);
    }
    void Row(int x,int y,string key,string val)
    {
        Label(key,x,y,14,Dim);
        Label(val,x+174,y,14,Text,true);
    }
    static string Counter(byte[] smart,int offset)
    {
        byte[] number=new byte[17];
        Buffer.BlockCopy(smart,offset,number,0,16);
        var n=new BigInteger(number);
        return n>999999999 ? n.ToString("0.00E+0") : n.ToString("N0");
    }
    void Overview()
    {
        byte[] smart=pages.ContainsKey("smart")?pages["smart"]:null;
        bool has=smart!=null, valid=pages.ContainsKey("controller");
        var card=Box(251,91,794,173,Card,15,Edge);
        card.Background=new LinearGradientBrush(C("#172941"),C("#103638"),12);
        for(int i=0;i<17;i++) for(int j=0;j<7;++j) Box(664+i*22,106+j*24,2,2,"#25545C",1);
        Board(696,130);
        Label(valid?(rom?"HG2283   /   ROM":"NVMe   /   PCIe"):"ЦЕЛЕВАЯ МОДЕЛЬ",277,113,12,Mint,true);
        Label(rom?"PCIe SSD":"Patriot P320",275,137,32,Text,true);
        string cap=has?(BitConverter.ToUInt64(pages["ns"],0)*512.0/(1L<<30)).ToString("F2")+" ГиБ":"1024 ГБ";
        Label(rom?"APR1M1R0   ·   Сервисный режим":cap+"    /    M.2 2280    /    HG2283",278,188,15,Text);
        Label(valid?"Версия    "+Identity.Text(pages["controller"],64,8):"Поиск запускается вручную",278,221,14,Dim);
        int temp=has?BitConverter.ToUInt16(smart,1):0;
        Metric(251,"Температура",temp>0 && temp<65535?(temp-273)+" °C":"—",Blue);
        Metric(453,"Доступный резерв",has?smart[3]+" %":"—",has&&smart[3]<smart[4]?Red:Mint);
        Metric(655,"Израсходовано",has?smart[5]+" %":"—",has&&smart[5]>=100?Gold:Text);
        Metric(856,"Наработка",has?Counter(smart,128)+" ч":"—",Text);
        Box(251,406,794,136,Card,12,Edge);
        Label("NVMe SMART",271,421,16,Text,true);
        if(has)
        {
            Badge(smart[0]==0?"Без предупреждений":"Внимание   ·   "+smart[0].ToString("X2")+"h",842,418,smart[0]==0?Mint:Gold,
                smart[0]==0?"#163833":"#3A3024",184);
            Row(272,463,"Ошибки носителя",Counter(smart,160));
            Row(272,496,"Включения",Counter(smart,112));
            Row(650,463,"Только чтение",(smart[0]&8)==0?"Флаг снят":"Да");
            Row(650,496,"Активный слот",(pages["slot"][0]&7)+"   ·   "+Slot(pages["slot"]));
        }
        else
        {
            Label(rom?"В ROM доступен Flash ID. Для SMART нужен обычный режим.":"Подключите P320 напрямую через M.2 и нажмите «Прочитать SSD».",
                  272,459,15,Text);
            Label(rom?"Подготовьте сохранённый профиль с того же SSD.":"Демо работает без подключения накопителя и не отправляет команды.",272,490,14,Dim);
        }
        ButtonAt("Прочитать SSD",251,561,168,()=>Probe(false),!demo&&!locked,Mint,Bg);
        ButtonAt(demo?"Выйти из демо":"Демо",431,561,146,ToggleDemo);
        if(has&&Identity.Text(pages["controller"],64,8)=="APF1M3R0")
            ButtonAt("Сверить профиль",589,561,213,CompareIdentity,live);
        else ButtonAt("Сохранить профиль",589,561,213,SaveIdentity,live&&has&&Identity.Text(pages["controller"],64,8)=="APF1M3R1");
        ButtonAt("Экспорт отчёта",814,561,231,Export,valid);
    }
    static string Slot(byte[] slots)
    {
        int slot=slots[0]&7;
        return slot==0?"—":Identity.Text(slots,slot*8,8);
    }
    void Banks()
    {
        bool found=fid!=null;
        bool ok=found && Matches(fid);
        Box(251,91,794,132,Card,12,Edge);
        Label("NAND   /   "+(found?fidSource:"НЕТ ДАННЫХ"),274,108,13,Dim,true);
        Label(ok?"SK hynix V7 TLC":found?"Другой профиль NAND":"Карта банков",272,131,26,Text,true);
        Label(found?"CE 00    "+Code(fid,0):"Прочитайте ROM или откройте 512-байтный ответ D2/90.",274,180,15,Blue,false,0,found);
        if(found) Badge(ok?"HYV7   ·   16 CE":"Нет совпадения",851,141,ok?Mint:Gold,ok?"#163833":"#392F22",165);
        Label("Первые 16 позиций ответа Flash ID",252,246,16,Text,true);
        for(int k=0;k<16;k++)
        {
            int x=251+k%4*201,y=285+k/4*62;
            Box(x,y,190,52,Card,9,Edge);
            Label("CE "+k.ToString("00"),x+12,y+7,12,Dim,true,0,true);
            Label(found?Code(fid,k):"—",x+12,y+25,12,found?(ok?Mint:Gold):Dim,false,0,true);
        }
        ButtonAt("Считать из ROM",251,561,197,()=>Probe(true),rom&&live&&!demo&&fid==null,Mint,Bg);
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
        Step(1,"Заводские данные Patriot",profile==null?"Сохраните профиль до входа в ROM. Используйте тот же ПК и слот.":"Загружен профиль P320 1024 ГБ   ·   S/N …"+profile.Serial.Substring(15),
            "Открыть профиль",LoadIdentity,!demo,profile!=null);
        bool ready=live&&rom&&fid!=null&&Matches(fid);
        Step(2,"Проверка ROM и памяти",ready?"16 CE совпали с профилем SK hynix V7.":"Сначала прочитайте SSD в ROM, затем Flash ID. Нужен Phison 1.5.0.0.",
            ready?"Показать ID":rom?"К Flash ID":"К диагностике",()=>{tab=rom?1:0; Draw();},!demo,ready);
        bool enabled=ready&&!demo&&profile!=null&&profile.Location==slotPath&&bin!=null;
        Label(ready&&profile!=null&&profile.Location!=slotPath?"Другой слот PCIe. Прошивка заблокирована.":demo?"В демо команды SSD заблокированы.":"Стирание потребует отдельного подтверждения.",253,571,14,Dim);
        ButtonAt("Загрузить APB в ОЗУ",808,561,237,Launch,enabled,Red,Bg);
    }
    void HelpPage()
    {
        string[] topics={"01    Обычный режим","02    ROM и Flash ID","03    Восстановление F1","04    После передачи"};
        string[] details={
            "Подключите один P320 по M.2. Для сервисного доступа запустите программу от имени администратора. Если исходная версия APF1M3R1, сохраните профиль на другом диске. Храните его в тайне.",
            "Работайте только с обесточенной платой. Для чтения ID нужны APR1M1R0 и драйвер Phison 1.5.0.0. Если не знаете, как безопасно войти в ROM, остановитесь. Файл .bin служит только для просмотра.",
            "Это экспериментальная процедура для одного варианта платы. Она уничтожает данные и может сделать SSD непригодным. Программа не ставит драйверы. Для работы с важными данными обратитесь к специалисту.",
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
