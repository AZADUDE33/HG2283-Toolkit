using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Markup;

internal sealed partial class Desk : Window
{
    const string Bg="#0C111B", Rail="#111926", Card="#141F30", Edge="#27354A",
        Dim="#99ACC4", Text="#F0F5FE", Mint="#55E3C0", Blue="#8EB5FF", Gold="#FFC37D", Red="#FF938D";
    readonly Canvas root = new Canvas { Width=1080, Height=692, Background=B(Bg) };
    static Color C(string color) { return (Color)ColorConverter.ConvertFromString(color); }
    static SolidColorBrush B(string color) { return new SolidColorBrush(C(color)); }
    T At<T>(T child, double x, double y) where T : UIElement
    {
        root.Children.Add(child);
        Canvas.SetLeft(child,x); Canvas.SetTop(child,y); return child;
    }
    Border Box(double x,double y,double w,double h,string color=Card,double radius=13,string stroke=null)
    {
        return At(new Border { Width=w, Height=h, Background=B(color), CornerRadius=new CornerRadius(radius),
            BorderThickness=new Thickness(stroke==null?0:1), BorderBrush=B(stroke??color) },x,y);
    }
    TextBlock Label(string text,double x,double y,double size=14,string color=Text,bool bold=false,
                    double width=0,bool mono=false)
    {
        var block = new TextBlock { Text=text, FontSize=size, Foreground=B(color),
            FontFamily=new FontFamily(mono?"Consolas":"Segoe UI"),
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal };
        if(width>0) { block.Width=width; block.TextWrapping=TextWrapping.Wrap; }
        return At(block,x,y);
    }
    static ControlTemplate Buttons()
    {
        return (ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                  xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
                <Border x:Name='bg' CornerRadius='8' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>
                  <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Opacity' Value='0.80'/></Trigger>
                  <Trigger Property='IsPressed' Value='True'><Setter TargetName='bg' Property='Opacity' Value='0.60'/></Trigger>
                  <Trigger Property='IsEnabled' Value='False'><Setter TargetName='bg' Property='Opacity' Value='0.68'/><Setter TargetName='bg' Property='Background' Value='#25344A'/><Setter Property='Foreground' Value='#C5D1E2'/></Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>");
    }
    readonly ControlTemplate buttonStyle=Buttons();
    Button ButtonAt(string title,double x,double y,double w,Action act,bool enabled=true,string bg="#24344A",
                    string fg=Text,double h=40,bool nav=false)
    {
        Button b=At(new Button {Content=title, Width=w, Height=h, Foreground=B(fg), Background=B(bg),
            FontSize=nav?15:14, FontWeight=FontWeights.SemiBold, Template=buttonStyle, IsEnabled=enabled && !busy,
            Cursor=System.Windows.Input.Cursors.Hand, HorizontalContentAlignment=nav?HorizontalAlignment.Left:HorizontalAlignment.Center,
            Padding=new Thickness(nav?46:0,0,0,0)},x,y);
        if(!b.IsEnabled) b.Foreground=B("#C5D1E2");
        b.Click+=delegate { if(!busy) try { act(); } catch(Exception ex) { Error(ex); } };
        return b;
    }
    void Glyph(string geometry,double x,double y,string color)
    {
        At(new Path { Data=Geometry.Parse(geometry), Stroke=B(color), StrokeThickness=1.65,
            StrokeLineJoin=PenLineJoin.Round, StrokeEndLineCap=PenLineCap.Round,
            StrokeStartLineCap=PenLineCap.Round, IsHitTestVisible=false },x,y);
    }
    void Badge(string title,double x,double y,string accent,string shade,double w)
    {
        Box(x,y,w,29,shade,14);
        Box(x+13,y+11,7,7,accent,4);
        Label(title,x+28,y+5,13,accent,true);
    }
    // A vector illustration of the M.2 board, rendered with the window at any DPI.
    void Board(int x,int y)
    {
        Box(x+4,y+9,298,84,"#0C1927",9);
        Box(x,y,300,84,"#115459",8,"#409890");
        for(int i=0;i<17;++i)
            if(i!=4 && i!=5) Box(x+297,y+4+i*4.5,16,3,"#E7C286",0);
        Box(x-6,y+31,19,21,"#13283A",11,"#EECD92");
        for(int i=0;i<6;++i)
        {
            Box(x+14,y+10+i*3,253-i*2,1,"#3A807C",0);
            Box(x+18,y+72-i*3,252-i*2,1,"#3A807C",0);
        }
        for(int i=0;i<3;++i)
        {
            int left=x+26+i*62;
            Box(left,y+13,55,58,"#0F2030",4,"#4C7276");
            Box(left+6,y+19,4,4,"#66828C",2);
            for(int j=0;j<3;++j) Box(left+11,y+41+j*5,33-j*6,2,"#294152",1);
        }
        Box(x+220,y+14,57,57,"#1B3345",4,"#6EA7A0");
        Label("2283",x+232,y+34,14,Mint,true,0,true);
        for(int i=0;i<7;++i) Box(x+210,y+13+i*9,5,5,"#D4B486",1);
        for(int i=0;i<5;++i) Box(x+283,y+16+i*11,7,4,"#A5D2C4",1);
    }
    void Chrome()
    {
        root.Children.Clear();
        Box(0,0,217,692,Rail,0);
        Box(216,0,1,692,Edge,0);
        Box(23,30,42,42,Mint,11);
        Glyph("M 1,2 L 1,21 M 7,2 L 7,21 M 1,12 L 21,12 M 15,2 L 15,21 M 21,2 L 21,21",33,39,Bg);
        Label("HG2283",77,23,23,Text,true);
        Label("T O O L K I T",78,53,12,Mint,true);
        Label("РАБОЧАЯ ОБЛАСТЬ",26,119,11,Dim,true);
        string[] names={"Диагностика","Flash ID","Прошивка","Справка"};
        string[] icons={"M 1,11 L 5,11 8,3 13,18 16,11 21,11",
            "M 3,4 H 17 V 18 H 3 Z M 7,0 V 4 M 13,0 V 4 M 7,18 V 22 M 13,18 V 22 M 0,8 H 3 M 0,14 H 3 M 17,8 H 20 M 17,14 H 20 M 8,9 H 12 V 13 H 8 Z",
            "M 3,15 V 19 H 19 V 15 M 11,2 V 14 M 5,8 L 11,2 17,8",
            "M 1,3 H 7 L 11,5 15,3 H 21 V 18 H 15 L 11,20 7,18 H 1 Z M 11,5 V 20"};
        for(int i=0;i<4;++i)
        {
            int k=i, top=148+i*53;
            string color=tab==i?Mint:Dim;
            ButtonAt(names[i],15,top,187,delegate{tab=k; Draw();},true,tab==i?"#17373B":Rail,color,44,true);
            Glyph(icons[i],30,top+11,color);
        }
        Box(25,538,166,1,Edge,0);
        Label("PATRIOT  /  P320",26,559,13,Text,true);
        Label("M.2   ·   PCIe   ·   NVMe",26,581,13,Dim);
        Label("v1.0.0   /   Windows x64",26,636,12,Dim,false,0,true);
        Label(names[tab],251,24,29,Text,true);
        if(demo) Badge("Демо-данные",901,33,Gold,"#382B23",144);
        else if(live) Badge(rom?"ROM Mode":"APF Mode",918,33,Mint,"#153832",127);
        else Badge("Без связи",918,33,Dim,Card,127);
        Box(251,620,794,1,Edge,0);
        Label(status,252,636,13,statusColor,false,790);
        if(progress>=0) Box(251,619,7.94*progress,3,Mint,1);
    }
}
