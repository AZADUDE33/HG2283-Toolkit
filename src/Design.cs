using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Collections.Generic;

internal sealed partial class Desk : Window
{
    const string Bg="#0C111B", Rail="#111926", Card="#141F30", Edge="#27354A",
        Dim="#99ACC4", Text="#F0F5FE", Mint="#55E3C0", Blue="#8EB5FF", Gold="#FFC37D", Red="#FF938D";
    readonly Canvas root = new Canvas { Width=1080, Height=692, Background=B(Bg) };
    static readonly Dictionary<string,SolidColorBrush> brushes = new Dictionary<string,SolidColorBrush>();
    static readonly FontFamily sans = new FontFamily("Segoe UI"), code = new FontFamily("Consolas");
    static Color C(string color) { return B(color).Color; }
    static SolidColorBrush B(string color)
    {
        SolidColorBrush brush;
        if(!brushes.TryGetValue(color,out brush))
        {
            brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            brushes.Add(color,brush);
        }
        return brush;
    }
    TextBlock Line(string text,double x,double y,double width,double size=14,string color=Text,bool bold=false,bool mono=false)
    {
        var t=Label(text,x,y,size,color,bold,0,mono);
        t.Width=width;
        t.TextTrimming=TextTrimming.CharacterEllipsis;
        t.ToolTip=text;
        return t;
    }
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
            FontFamily=mono?code:sans,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal };
        if(width>0) { block.Width=width; block.TextWrapping=TextWrapping.Wrap; }
        return At(block,x,y);
    }
    static ControlTemplate Buttons()
    {
        var border=new FrameworkElementFactory(typeof(Border),"Fill");
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        border.AppendChild(content);
        var template=new ControlTemplate(typeof(Button)){VisualTree=border};
        foreach(var prop in new[]{UIElement.IsMouseOverProperty,Button.IsPressedProperty,UIElement.IsEnabledProperty})
        {
            var trigger=new Trigger {Property=prop,Value=prop!=UIElement.IsEnabledProperty};
            trigger.Setters.Add(new Setter(UIElement.OpacityProperty,prop==UIElement.IsMouseOverProperty?0.84:0.65,"Fill"));
            if(prop==UIElement.IsEnabledProperty) trigger.Setters.Add(new Setter(Border.BackgroundProperty,B("#25344A"),"Fill"));
            template.Triggers.Add(trigger);
        }
        return template;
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
    // One retained drawing replaces over 175 separate UI elements.
    static DrawingImage silicon;
    void Board(int x,int y)
    {
        if(silicon==null)
        {
            DrawingGroup g=new DrawingGroup();
            using(var d=g.Open())
            {
                Action<double,double,double,double,string,double> rect=(a,b,w,h,c,r)=>
                    d.DrawRoundedRectangle(B(c),null,new Rect(a,b,w,h),r,r);
                for(int i=0;i<17;i++) for(int j=0;j<7;j++) rect(i*22,j*24,2,2,"#25545C",1);
                rect(36,33,298,84,"#0C1927",9);
                rect(32,24,300,84,"#409890",8);rect(33,25,298,82,"#115459",7);
                for(int i=0;i<17;i++) if(i!=4&&i!=5)rect(329,28+i*4.5,16,3,"#E7C286",0);
                rect(26,55,19,21,"#EECD92",10);rect(27,56,17,19,"#13283A",9);
                for(int i=0;i<6;i++)
                {
                    rect(46,34+i*3,253-i*2,1,"#3A807C",0);
                    rect(50,96-i*3,252-i*2,1,"#3A807C",0);
                }
                for(int i=0;i<3;i++)
                {
                    int left=58+i*62;
                    rect(left,37,55,58,"#4C7276",4);rect(left+1,38,53,56,"#0F2030",3);
                    rect(left+6,43,4,4,"#66828C",2);
                    for(int j=0;j<3;j++) rect(left+11,65+j*5,33-j*6,2,"#294152",1);
                }
                rect(252,38,57,57,"#6EA7A0",4);rect(253,39,55,55,"#1B3345",3);
                for(int i=0;i<7;++i)rect(242,37+i*9,5,5,"#D4B486",1);
                for(int i=0;i<5;++i)rect(315,40+i*11,7,4,"#A5D2C4",1);
            }
            silicon=new DrawingImage(g);silicon.Freeze();
        }
        At(new Image {Source=silicon,Stretch=Stretch.None},x,y);
        Label(chosen!=null&&chosen.Patriot?"2283":"NVMe",x+264,y+58,14,Mint,true,0,true);
    }
    TextBlock statusLine;
    Border progressBar;
    void Chrome()
    {
        root.Children.Clear();
        Box(0,0,217,692,Rail,0);
        Box(216,0,1,692,Edge,0);
        Box(23,30,42,42,Mint,11);
        Glyph("M 1,2 L 1,21 M 7,2 L 7,21 M 1,12 L 21,12 M 15,2 L 15,21 M 21,2 L 21,21",33,39,Bg);
        Label("HG2283",77,23,23,Text,true);
        Label("T O O L K I T",78,53,12,Mint,true);
        Label("ДИАГНОСТИКА",26,112,11,Dim,true);
        string[] names={"Обзор","Flash ID","Режим F1","Справка","Накопители","SMART","Прошивка"};
        string[] icons={"M 1,11 L 5,11 8,3 13,18 16,11 21,11",
            "M 3,4 H 17 V 18 H 3 Z M 7,0 V 4 M 13,0 V 4 M 7,18 V 22 M 13,18 V 22 M 0,8 H 3 M 0,14 H 3 M 17,8 H 20 M 17,14 H 20 M 8,9 H 12 V 13 H 8 Z",
            "M 1,18 L 10,2 19,18 Z M 10,8 L 10,12 M 10,15 V 15.4",
            "M 1,3 H 7 L 11,5 15,3 H 21 V 18 H 15 L 11,20 7,18 H 1 Z M 11,5 V 20",
            "M 1,4 H 20 V 10 H 1 Z M 1,13 H 20 V 19 H 1 Z M 15,7 H 17 M 15,16 H 17",
            "M 2,18 H 21 M 5,14 V 9 M 11,14 V 3 M 17,14 V 6",
            "M 3,15 V 19 H 19 V 15 M 11,2 V 14 M 5,8 L 11,2 17,8"};
        int[] order={4,0,5,6,1,2,3};
        for(int i=0;i<order.Length;++i)
        {
            int k=order[i], top=140+i*48+(i>=4?37:0);
            string color=tab==k?Mint:Dim;
            ButtonAt(names[k],15,top,187,delegate{if(k!=tab){tab=k; detailPage=0;Draw();}},true,tab==k?"#17373B":Rail,color,41,true);
            Glyph(icons[k],30,top+10,color);
        }
        Label("ИНСТРУМЕНТЫ",26,343,11,Dim,true);
        Box(25,534,166,1,Edge,0);
        ButtonAt(demo?"Завершить демо":"Демо без дисков",19,560,178,ToggleDemo,!locked,demo?"#3A3024":"#203046",demo?Gold:Text);
        Label("v1.1.0   /   Windows x64",26,636,12,Dim,false,0,true);
        Label(names[tab],251,24,29,Text,true);
        if(tab!=4)
        {
            string target=chosen==null?"Выбрать диск":Caption(chosen);
            if(target.Length>30)target=target.Substring(0,28)+"…";
            ButtonAt(target+"   ▾",590,28,286,delegate{tab=4; Draw();},true,Card,Dim,38);
        }
        if(demo) Badge("Демо-данные",901,33,Gold,"#382B23",144);
        else if(live) Badge(rom?"ROM Mode":"Данные сняты",901,33,Mint,"#153832",144);
        else Badge(busy?"Запрос…":"Локально",914,33,Dim,Card,131);
        Box(251,620,794,1,Edge,0);
        statusLine=Label(status,252,635,13,statusColor,false,790);
        progressBar=Box(251,619,Math.Max(0,7.94*progress),3,Mint,1);
    }
}
