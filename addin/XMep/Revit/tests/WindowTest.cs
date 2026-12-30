using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal static class WindowTest
{
    const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static void Trap(Assembly route, bool accept)
    {
        var settings = route.GetType("XMEP.BoLenh.TrapSettings", true);
        var original = settings.GetField("Default", Static).GetValue(null);
        var dialog = route.GetType("XMEP.BoLenh.TrapSettingsWindow", true);
        var window = (Window)Activator.CreateInstance(dialog, Instance, null, new[]{original}, null);
        window.Opacity = 0;
        window.ShowActivated = false;
        var body = (StackPanel)window.Content;
        var fields = body.Children.OfType<TextBox>().ToArray();
        var actions = body.Children.OfType<StackPanel>().Single().Children.OfType<Button>().ToArray();
        var apply = actions.Single(b => b.IsDefault);
        var reset = actions.Single(b => !b.IsDefault && !b.IsCancel);
        Require(actions.Count(b => b.IsCancel)==1, "Missing cancel");
        Exception error = null;
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => {
            try
            {
                fields[0].Text = "0";
                fields[1].Text = "351,7";
                Click(apply);
                Require(window.IsVisible && body.Children.OfType<TextBlock>().Last().Text.Length>0, "Invalid trap size");
                Click(reset);
                Require(fields.All(f => f.Text=="150"), "Trap reset");
                fields[0].Text = "215,5";
                fields[1].Text = "322.75";
                if (accept) Click(apply);
                else window.Close();
            }
            catch (Exception e) { error = e; }
            finally { if (window.IsVisible) window.Close(); }
        }));
        bool? result = window.ShowDialog();
        if (error!=null) throw error;
        Require(result==accept, "Trap dialog result");
        var next = dialog.GetProperty("Result", Instance).GetValue(window, null);
        var values = (double[])settings.GetMethod("Sizes", Instance).Invoke(next, null);
        Require(values[1]==(accept?215.5:150) && values[3]==(accept?322.75:150), "Trap dimensions");
    }

    internal static void Run(Assembly route, Assembly dim, Assembly level)
    {
        Trap(route, false);
        Trap(route, true);
        var identity = dim.GetType("XMEP.DimMEP.NativeDimensions", true).GetMethod("StableIdentity", Static);
        foreach (var key in new[]{"XMEP_TDC_CENTER:136:3", "A:17:8", "XMEP_TDC_CENTER:136"})
            Require((string)identity.Invoke(null,new object[]{key})==
                (key.StartsWith("XMEP_",StringComparison.Ordinal)?"XMEP_TDC_CENTER:136":key), "Dim identity");

        var type = level.GetType("XMEP.DoiLevel.SelectionWindow", true);
        var window = (Window)type.GetMethod("BuildWindow", Static).Invoke(null, new object[]{"L2 & Tầng 2"});
        try
        {
            Require(((TextBlock)window.FindName("TargetLevel")).Text=="Tầng đích · L2 & Tầng 2", "Target level");
            Require(!((Button)window.FindName("Apply")).IsEnabled, "Empty selection");
        }
        finally { window.Close(); }
        Console.WriteLine("PASS trap reset, invalid, dismiss and apply; Dim identity; Level target and empty selection");
    }
}
