// Offline benchmark. Use an official local build. No window is shown or device opened.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

internal static class LayoutBench
{
    [STAThread]
    static int Main(string[] args)
    {
        const BindingFlags scope = BindingFlags.Instance | BindingFlags.NonPublic;
        var clock = Stopwatch.StartNew();
        Type type = Assembly.LoadFile(Path.GetFullPath(args[0])).GetType("Desk", true);
        object ui = Activator.CreateInstance(type, true);
        type.GetMethod("ToggleDemo", scope).Invoke(ui, null);
        Canvas root = (Canvas) type.GetField("root", scope).GetValue(ui);
        var draw = type.GetMethod("Draw", scope);
        var size = new Size(root.Width, root.Height);
        Action layout = delegate { root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout(); };
        layout();
        var startup = clock.ElapsedMilliseconds;
        var proc = Process.GetCurrentProcess();
        long memory = proc.PrivateMemorySize64;
        int items = root.Children.Count;
        clock.Restart();
        for(int i=0; i<50; i++) { draw.Invoke(ui, null); layout(); }
        Console.WriteLine("{0}  first layout {1} ms, private {2:F1} MiB, {3} children, 50 layouts {4} ms",
            Path.GetFileName(args[0]), startup, memory/1048576.0, items, clock.ElapsedMilliseconds);
        return 0;
    }
}
