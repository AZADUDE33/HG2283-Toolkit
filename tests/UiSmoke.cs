// Build alongside the UI sources in a test executable only.
// This program never calls the discovery routine or either transport.
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Text;

internal sealed partial class Desk
{
    static void AssertUI(bool ok, string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }
    void TestLayout()
    {
        Draw();
        Size bounds=new Size(root.Width,root.Height);
        root.Measure(bounds);
        root.Arrange(new Rect(bounds));
        root.UpdateLayout();
        foreach(FrameworkElement e in root.Children)
        {
            if(Canvas.GetLeft(e)+e.ActualWidth>root.Width+1 ||
                Canvas.GetTop(e)+e.ActualHeight>root.Height+1)
                throw new InvalidOperationException("Outside canvas, tab "+tab+" "+e);
        }
    }
    internal void Exercise()
    {
        ToggleDemo();
        foreach(DiskChoice sample in choices)
        {
            SelectDisk(sample);
            AssertUI(demo&&!live&&!CanRunF1&&!CanProfile,"Demo reached service operation");
            AssertUI((sample.Number==0)==(fid!=null),"Stale Flash ID");
            foreach(int page in new[]{4,0,1,2,3,5,6})
            {
                tab=page;TestLayout();
                if(tab==2)AssertUI(!root.Children.OfType<Button>().Single(
                    b=>b.Content.ToString().Contains("APB")).IsEnabled,"APB enabled in demo");
            }
            var log=new StringWriter();
            if(pages.ContainsKey("controller"))
                Encoding.ASCII.GetBytes("SENSITIVE-IDENTITY").CopyTo(pages["controller"],4);
            WriteReport(log);
            AssertUI(!log.ToString().Contains("SENSITIVE-IDENTITY") &&
                     log.ToString().Contains("DEMO") && log.ToString().Contains(sample.Name),"Export leak");
        }
        SelectDisk(choices[0]);
        for(bankPage=0;bankPage<4;bankPage++){tab=1;TestLayout();}
        var id=Samples.Flash();
        AssertUI(NandVendor(id)=="SK hynix","ID decode");
        id[8]=0x2c;
        AssertUI(!Matches(id) && NandVendor(id).Contains("Разные"),"Mixed ID accepted");
        var original=chosen;
        var denied=new DiskChoice { Blocked=true, Name="Excluded", Number=2 };
        choices=new[]{denied};
        SelectDisk(denied);
        AssertUI(chosen==original,"Protected entry selected");
        var test=Samples.Load(original);
        test.Pages["smart"]=new byte[512];
        report=NativeReport(original,test.Pages);
        pages=report.Pages;
        AssertUI(!pages.ContainsKey("smart"),"Blank SMART accepted");
        tab=5;TestLayout();WriteReport(new StringWriter());
        profile=null;live=true;demo=false;rom=true;fidSource="ФАЙЛ";
        AssertUI(!CanRunF1,"File accepted as live ID");
        ClearState();
        AssertUI(!CanRunF1 && !live && !rom && chosen==null && fid==null &&
                 report==null && pages.Count==0 && profile==null,"Stale device state");
        foreach(int page in new[]{4,0,1,2,3,5,6}){tab=page;TestLayout();}
    }
}

internal static class UiSmoke
{
    [STAThread]
    static int Main()
    {
        try
        {
            var window=(Desk)Activator.CreateInstance(typeof(Desk),true);
            window.Exercise();
            Console.WriteLine("PASS 4 disk fixtures, 7 views, exports, session reset and F1 interlocks");
            return 0;
        }
        catch(Exception e) {Console.Error.WriteLine(e);return 1;}
    }
}
