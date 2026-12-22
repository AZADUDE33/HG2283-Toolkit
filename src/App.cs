using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

[assembly:AssemblyTitle("HG2283 Toolkit")]
[assembly:AssemblyVersion("1.0.0.0")]
[assembly:AssemblyProduct("HG2283 Toolkit for Patriot P320")]
[assembly:AssemblyDescription("Independent NVMe diagnostics and experimental HYV7 recovery")]

internal sealed partial class Desk
{
    int tab,progress=-1;
    bool live,rom,demo,busy,locked;
    string status="Ожидание   ·   Связь с SSD не устанавливалась",statusColor=Dim;
    string fidSource,bin,slotPath;
    Identity profile;
    byte[] fid;
    Dictionary<string,byte[]> pages=new Dictionary<string,byte[]>();
    void Notice(string message,string color=Dim,int percent=-1)
    {
        status=message; statusColor=color; progress=percent;
        Draw();
    }
    void Error(Exception ex)
    {
        string msg=ex.GetBaseException().Message;
        Notice("Остановлено   ·   "+(msg.Length>145?msg.Substring(0,142)+"…":msg),Red);
        MessageBox.Show(this,msg,"HG2283  /  Операция остановлена",MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    Desk()
    {
        Title="HG2283 Toolkit    /    Patriot P320";
        Width=Math.Min(1096,SystemParameters.WorkArea.Width);
        Height=Math.Min(731,SystemParameters.WorkArea.Height);
        MinWidth=750; MinHeight=500; Background=B(Bg);
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Content=new Viewbox { Child=root, Stretch=Stretch.Uniform };
        Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){e.Cancel=busy;};
        Draw();
    }
    void ClearState()
    {
        pages.Clear(); profile=null; live=rom=demo=false; fid=null; slotPath=null; fidSource=null;
    }
    void Reset()
    {
        ClearState(); bin=null;
        Notice("Сеанс очищен");
    }
    static string Code(byte[] data,int index)
    {
        return BitConverter.ToString(data,index*8,8).Replace('-',' ');
    }
    static bool Matches(byte[] data)
    {
        try { Qualification.Fid(data);return true; }
        catch(InvalidDataException){return false;}
    }
    void ToggleDemo()
    {
        bool entering=!demo;
        ClearState(); bin=null;
        if(!entering) {Reset(); return;}
        demo=true;
        byte[] c=new byte[4096],n=new byte[4096],s=new byte[512],f=new byte[512];
        Encoding.ASCII.GetBytes("Patriot M.2 P320 1024GB").CopyTo(c,24);
        Encoding.ASCII.GetBytes("APF1M3R0").CopyTo(c,64);
        Encoding.ASCII.GetBytes("APF1M3R0").CopyTo(f,8);
        f[0]=1;
        BitConverter.GetBytes(Identity.Sectors).CopyTo(n,0);
        s[1]=52; s[2]=1; s[3]=100; s[4]=10; s[5]=2;
        BitConverter.GetBytes(87).CopyTo(s,112);
        BitConverter.GetBytes(1264).CopyTo(s,128);
        pages.Add("controller",c);pages.Add("ns",n);pages.Add("smart",s);pages.Add("slot",f);
        fid=new byte[512];fidSource="ДЕМО";
        for(int i=0;i<16;i++)new byte[]{173,126,40,11,0,192,0,0}.CopyTo(fid,i*8);
        Notice("Демо   ·   Данные смоделированы. Все команды накопителя отключены.",Gold);
    }
    bool Agree(string prompt)
    {
        return MessageBox.Show(this,prompt,"HG2283  /  Подтверждение",MessageBoxButton.YesNo,
            MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    }
    async void Work(string initial,Action run,Action finish)
    {
        if(busy)return;
        busy=true;
        Notice(initial,Blue);
        try
        {
            await Task.Run(run);
            busy=false;
            finish();
        }
        catch(Exception e)
        {
            busy=false;
            if(locked)ClearState();
            Error(e);
        }
    }
    void Probe(bool flash)
    {
        if(demo || locked || (flash&&(!rom||!live||fid!=null)))return;
        if(flash && !Agree("Подтвердите, что в ROM находится именно Patriot P320. Команды D0 и D2/90 могут изменить служебное состояние или вызвать зависание. Считать Flash ID?"))return;
        var old=slotPath;
        pages.Clear(); live=rom=false; fid=null;
        Dictionary<string,byte[]> sample=null; string location=null;
        Work("Чтение контроллера…",delegate{
            location=PatriotPort.Location();
            if(String.IsNullOrEmpty(location)||(flash && location!=old))throw new InvalidOperationException("Проверьте P320 и его слот PCIe.");
            sample=PatriotPort.Read(flash);
            if(PatriotPort.Location()!=location)throw new InvalidOperationException("Слот изменился.");
        },delegate{
            pages=sample; slotPath=location; live=true; rom=!pages.ContainsKey("ns");
            if(flash) {fid=pages["fid"];fidSource="ROM"; Notice(Matches(fid)?"Совпадение HYV7   ·   16 CE":"Профиль NAND не подходит",Matches(fid)?Mint:Gold);}
            else Notice(rom?"ROM обнаружен. Перейдите на вкладку Flash ID.":"Диагностика завершена   ·   "+DateTime.Now.ToString("HH:mm:ss"),Mint);
        });
    }
    string Open(string filter)
    {
        var picker=new OpenFileDialog { Filter=filter,CheckFileExists=true };
        return picker.ShowDialog(this)==true?picker.FileName:null;
    }
    string Save(string filter,string file)
    {
        var picker=new SaveFileDialog { Filter=filter, FileName=file,OverwritePrompt=true };
        if(picker.ShowDialog(this)!=true)return null;
        if(File.Exists(picker.FileName))throw new IOException("Выберите новое имя. Перезапись файлов отключена.");
        return picker.FileName;
    }
    void SaveIdentity()
    {
        if(!live||rom||demo)return;
        var identity=new Identity(pages["controller"],pages["ns"],slotPath);
        if(!Agree("Профиль содержит серийный номер и EUI. Сохраните его на другом диске. Читать его сможет текущая учётная запись Windows. Продолжить?"))return;
        string file=Save("Профиль P320|*.p320","Patriot.p320");
        if(file==null)return;
        identity.Save(file);
        Notice("Личный профиль сохранён. Не публикуйте этот файл.",Mint);
    }
    void CompareIdentity()
    {
        if(!live||rom||demo)return;
        string file=Open("Профиль P320|*.p320");
        if(file==null)return;
        var previous=Identity.Load(file);
        if(!previous.VerifyRestored(pages["controller"],pages["ns"],pages["slot"],slotPath))
            throw new InvalidDataException("Слот, S/N, EUI, модель, ёмкость или версия APF1M3R0 не совпали.");
        Notice("S/N, EUI, модель, объём, слот и APF1M3R0 совпали. Запись данных нужно проверить отдельно.",Mint);
    }
    void LoadIdentity()
    {
        string file=Open("Профиль P320|*.p320");
        if(file==null)return;
        profile=null;profile=Identity.Load(file);
        Notice("Профиль прочитан. Сверьте номер на наклейке и убедитесь, что плата осталась в том же слоте.");
    }
    void OpenFlash()
    {
        if(demo||live)return;
        string file=Open("Flash ID|*.bin");
        if(file==null)return;
        if(new FileInfo(file).Length!=512)throw new InvalidDataException("Ожидается ответ объёмом 512 байт.");
        var bytes=File.ReadAllBytes(file);
        if(bytes.Length!=512)throw new InvalidDataException("Размер ответа изменился.");
        fid=bytes;fidSource="ФАЙЛ";
        Notice("Автономный просмотр. Данные из файла не разрешают прошивку.");
    }
    void SaveFlash()
    {
        string file=Save("Flash ID|*.bin","Flash-ID.bin");
        if(file==null)return;
        using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write))stream.Write(fid,0,fid.Length);
        Notice("Ответ Flash ID сохранён.",Mint);
    }
    void Export()
    {
        string file=Save("Текстовый отчёт|*.txt",demo?"Demo.txt":"HG2283.txt");
        if(file==null)return;
        using(var writer=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write),Encoding.UTF8))
        {
            writer.WriteLine("HG2283 Toolkit | "+(demo?"DEMO":rom?"ROM":"APF"));
            writer.WriteLine("Model = "+Identity.Text(pages["controller"],24,40));
            writer.WriteLine("Firmware = "+Identity.Text(pages["controller"],64,8));
            if(!rom)
            {
                var s=pages["smart"];
                writer.WriteLine("Namespace LBA = "+BitConverter.ToUInt64(pages["ns"],0));
                writer.WriteLine("Active slot firmware = "+Slot(pages["slot"]));
                writer.WriteLine("Critical Warning = 0x"+s[0].ToString("X2"));
                writer.WriteLine("Temperature K = "+BitConverter.ToUInt16(s,1));
                writer.WriteLine("Available Spare % = "+s[3]);
                writer.WriteLine("Percentage Used = "+s[5]);
                writer.WriteLine("Media errors = "+Counter(s,160));
                writer.WriteLine("Power cycles = "+Counter(s,112));
                writer.WriteLine("Power on hours = "+Counter(s,128));
            }
            if(fid!=null)writer.WriteLine("Matches HYV7 x16 = "+Matches(fid));
        }
        Notice("Отчёт сохранён без серийного номера, EUI и пути к устройству.",Mint);
    }
    void Package()
    {
        string file=Open("MPTool 1.3.4 HYV7|APF1M3R0.bin");
        if(file==null)return;
        bin=null;
        Work("Проверка файлов MPTool…",delegate{Firmware.Inspect(file); InfoBlock.LoadApi(file);},
            delegate{bin=file; Notice("APF1M3R0.bin и PCIe_MPAPI.dll проверены локально.",Mint);});
    }
    bool ConfirmErase(int limit)
    {
        if(limit!=0)return Agree("Диск уже стёрт. Обнаружено до "+limit+" ранних дефектов на кристалл при пределе 60. Повышение допуска до 64 увеличивает риск повторного отказа. Предел поздних дефектов останется равен 1. Повысить допуск и продолжить запись R0?");
        Window w=new Window {Owner=this,Title="Подтверждение стирания Patriot P320",Width=515,Height=280,
            ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=B(Card)};
        StackPanel layout=new StackPanel {Margin=new Thickness(23)};
        layout.Children.Add(new TextBlock {Text="Стирание необратимо. Будет установлена более старая APF1M3R0. Возможны отказ SSD и сброс SMART. Если это тот же Patriot в том же слоте, введите полный серийный номер с наклейки.",
            TextWrapping=TextWrapping.Wrap,Foreground=B(Text),FontSize=15});
        var input=new TextBox { MaxLength=19,FontSize=17, Margin=new Thickness(0,15,0,14),Padding=new Thickness(6)};
        layout.Children.Add(input);
        var line=new StackPanel {Orientation=Orientation.Horizontal};
        Button cancel=new Button {Content="Отмена",Width=115,Height=38,IsCancel=true};
        Button yes=new Button {Content="Стереть и прошить Patriot",Width=262,Height=38,Background=B(Red),Margin=new Thickness(12,0,0,0),IsEnabled=false};
        input.TextChanged+=delegate {yes.IsEnabled=input.Text==profile.Serial;};
        yes.Click+=delegate{w.DialogResult=input.Text==profile.Serial;};
        line.Children.Add(cancel);line.Children.Add(yes);layout.Children.Add(line);w.Content=layout;
        return w.ShowDialog()==true;
    }
    void Launch()
    {
        if(demo||locked||!live||!rom||profile==null||profile.Location!=slotPath||bin==null||
            fidSource!="ROM"||fid==null||!Matches(fid))return;
        if(!Agree("Проверьте плату и слот. Будут выполнены две настройки регистров и запуск APB из пакета в памяти SSD. Возможны потеря связи и зависание ПК. Перед стиранием потребуется номер с наклейки. Начать?"))return;
        locked=true;
        var task=new Recovery((s,p)=>Dispatcher.Invoke(()=>Notice(s,Blue,p)),
            limit=>Dispatcher.Invoke<bool>(()=>ConfirmErase(limit)),Thread.Sleep);
        Work("Подготовка APB…",()=>task.Run(bin,profile,fid),delegate{
            ClearState();
            Notice("Передача завершена. Полностью выключите ПК. После включения проверьте APF1M3R0 и SMART.",Mint,100);
        });
    }
    void Preview(string folder)
    {
        ToggleDemo();
        Directory.CreateDirectory(folder);
        for(tab=0;tab<3;++tab)
        {
            Draw();
            var size=new Size(root.Width,root.Height);
            root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            var bmp=new RenderTargetBitmap(1080,692,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(Path.Combine(folder,new[]{"preview.png","flash-id.png","firmware.png"}[tab])))
                encoder.Save(stream);
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if(args.Length==1&&args[0]=="--self-test")
            {
                Firmware.SelfTest();InfoBlock.SelfTest();FactoryPackets.SelfTest();Qualification.SelfTest();PatriotPort.SelfTest();
                return 0;
            }
            if(args.Length==2&&args[0]=="--preview"){new Desk().Preview(args[1]);return 0;}
            if(args.Length>0 && (args.Length!=1||args[0]!="--demo"))return 2;
            bool created;
            using(var mutex=new Mutex(true,@"Local\HG2283-Toolkit-Single-Session",out created))
            {
                if(!created){MessageBox.Show("Программа уже открыта.","HG2283 Toolkit");return 1;}
                var app=new Application(); var desk=new Desk();
                if(args.Length==1)desk.ToggleDemo();
                return app.Run(desk);
            }
        }
        catch(Exception ex){Console.Error.WriteLine(ex);if(args.Length==0)MessageBox.Show(ex.Message,"HG2283 Toolkit");return 1;}
    }
}
