using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

internal sealed partial class Desk
{
    IEnumerable<string> AtaRows()
    {
        byte[] data;
        if(!pages.TryGetValue("ata",out data))yield break;
        for(int p=2;p<362;p+=12)
        {
            if(data[p]==0)continue;
            yield return "ID "+data[p].ToString("X2")+"h\t"+data[p+3]+" / "+data[p+4];
        }
    }
    static string VersionText(byte[] data,int p,int count)
    {
        var s=Encoding.ASCII.GetString(data,p,count).Trim(' ','\0');
        return String.IsNullOrEmpty(s)||s.Any(c=>c<32||c>126)?"—":s;
    }
    IEnumerable<string> Slots()
    {
        byte[] fw,log;
        if(pages.TryGetValue("fwinfo",out fw))
        {
            for(int i=0;i<fw[9];i++)
            {
                int p=24+32*i,id=fw[p+8];
                yield return "Слот "+id+"\t"+VersionText(fw,p+16,16)+"\t"+
                    ((fw[p+9]&1)!=0?"Только чтение":(fw[8]&1)!=0?"Обновляемый":"—")+"\t"+
                    (fw[10]==id?"Активен":"")+(fw[11]==id?" Ожидает":"");
            }
        }
        else if(pages.TryGetValue("slot",out log))
        {
            byte[] ctrl;
            int count=pages.TryGetValue("controller",out ctrl)?(ctrl[260]>>1)&7:0;
            for(int i=1;i<=7;i++)
            {
                string version=VersionText(log,8*i,8);
                if(i>count && version=="—" && i!=(log[0]&7) && i!=((log[0]>>4)&7))continue;
                yield return "Слот "+i+"\t"+version+"\t"+
                    (i==1 && ctrl!=null && (ctrl[260]&1)!=0?"Только чтение":"—")+"\t"+
                    ((log[0]&7)==i?"Активен":"")+(((log[0]>>4)&7)==i?" Ожидает":"");
            }
        }
    }
    void Details()
    {
        if(report==null){EmptyPage();return;}
        byte[] smart;
        bool has=pages.TryGetValue("smart",out smart) && Health.Valid(smart);
        var rows=has?Health.Details(smart):AtaRows().ToArray();
        string title=has?"NVMe   /   SMART Health Information":rows.Length>0?"ATA   /   Текущее и худшее значение":"Ограниченный доступ к SMART";
        Box(251,91,794,100,Card,12,Edge);
        Label(title,272,104,17,Text,true);
        string text=has?Health.Warnings(smart[0]):rows.Length>0?
            "Смысл атрибутов зависит от производителя. Для сверки показаны их числовые ID.":
            "Драйвер не передал журнал. Отсутствие данных не подтверждает исправность накопителя.";
        Label(text,272,135,14,has?(smart[0]==0?Mint:Gold):Dim,false,742);
        if(rows.Length==0)rows=new[]{
            "Шина\t"+report.Bus,"Прогноз отказа Windows\t"+Flag(report.PredictFailure),
            "Поддержка TRIM\t"+Flag(report.Trim),"Задержка поиска\t"+Flag(report.SeekPenalty),
            "Температура\t"+(report.Temperature.HasValue?report.Temperature.Value+" °C":"—")};
        for(int col=0;col<2;++col)
        {
            int start=detailPage*16+col*8;
            if(start>=rows.Length)break;
            int x=251+col*403;
            Box(x,207,391,333,Card,11,Edge);
            for(int j=0;j<8 && start+j<rows.Length;j++)
            {
                var parts=rows[start+j].Split('\t');
                int y=219+j*40;
                Line(parts[0],x+16,y,207,13,Dim);
                Line(parts[1],x+223,y,151,14,Text,true).TextAlignment=System.Windows.TextAlignment.Right;
                if(j<7)Box(x+16,y+29,359,1,Edge,0);
            }
        }
        ButtonAt("К обзору",251,561,154,()=>{tab=0;Draw();});
        if(rows.Length>16)ButtonAt(detailPage==0?"Следующие ID":"Первые ID",420,561,196,()=>{detailPage=1-detailPage;Draw();});
        ButtonAt("Экспорт отчёта",825,561,220,Export,true,Mint,Bg);
    }
    void Versions()
    {
        if(report==null){EmptyPage();return;}
        var slots=Slots().ToArray();
        Box(251,91,794,106,Card,12,Edge);
        Line(report.Model,274,106,585,20,Text,true);
        Line("Текущая версия   ·   "+Known(report.Firmware),274,148,690,15,Blue,true);
        Badge("Просмотр",889,109,Mint,"#153832",132);
        int limit=Math.Min(7,slots.Length-detailPage*7);
        if(slots.Length==0)
        {
            Label("Слоты прошивки недоступны",253,238,19,Text,true);
            Label("Драйвер или переходник передаёт только общие сведения об устройстве. За USB-мостом версия может относиться к самому мосту.",253,286,15,Dim,false,706);
        }
        else
        {
            Label("СЛОТ",268,220,12,Dim,true);Label("ВЕРСИЯ",409,220,12,Dim,true);
            Label("АТРИБУТ",610,220,12,Dim,true);Label("СОСТОЯНИЕ",887,220,12,Dim,true);
            for(int i=0;i<limit;i++)
            {
                int y=247+i*42;
                var fields=slots[detailPage*7+i].Split('\t');
                Box(251,y,794,38,Card,7);
                Label(fields[0],268,y+9,14,Text,true);
                Line(fields[1],409,y+9,190,14,Blue,true,true);
                Line(fields[2],610,y+9,257,14,Dim);
                Line(fields[3].Trim(),887,y+9,150,14,Mint,true);
            }
        }
        ButtonAt("К обзору",251,561,145,()=>{tab=0;Draw();});
        if(slots.Length>0 && slots.Length<=4)
        {
            Box(251,438,794,97,Card,11,Edge);
            Label("Совместимость прошивки",272,450,15,Blue,true);
            Label("Информация о слоте не гарантирует совместимость образа. Используйте пакет производителя для точной модели и ревизии устройства.",272,479,14,Dim,false,741);
        }
        if(slots.Length>7)ButtonAt("Ещё слоты",411,561,152,()=>{detailPage=(detailPage+1)%((slots.Length+6)/7);Draw();});
        if(chosen.Patriot && !chosen.Rom)
        {
            bool r0=report.Firmware=="APF1M3R0";
            ButtonAt(r0?"Сверить профиль":"Сохранить профиль",583,561,228,r0?(Action)CompareIdentity:SaveIdentity,
                CanProfile && (r0 || report.Firmware=="APF1M3R1"));
        }
        ButtonAt("Экспорт отчёта",825,561,220,Export,true,Mint,Bg);
    }
}
