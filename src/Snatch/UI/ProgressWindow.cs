using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Snatch.Downloads;
using static Snatch.Localization.Strings;

namespace Snatch.UI;

internal sealed class ProgressWindow : BirchWindow
{
    private readonly TextBlock _title = Label("",16,"Text",true);
    private readonly TextBlock _rate = Label("",13,"Muted");
    private readonly TextBlock _subtitle = Label("",13.5,"Muted");
    private readonly Grid _symbol = new() { Width=30, Height=30, Margin=new(0,0,15,0) };
    private readonly RectangleGeometry _mask = new();
    private readonly Border _groove;
    private readonly Button _cancel, _retry, _hide;
    private readonly StackPanel _actions;
    private readonly DispatcherTimer _timer = new();
    private readonly Stopwatch _clock = new();
    private TimeSpan _left;
    private JobUpdate? _job;
    private bool _unknown;

    public ProgressWindow(Action dismiss, Action cancel, Action retry, Action<string> reveal)
        : base(SystemIntegration.Anchor.CardWidth,SystemIntegration.Anchor.CardHeight,passive:true)
    {
        var root = new DockPanel { Margin = new(20,0,10,0) };
        root.Children.Add(_symbol);
        _cancel = IconButton("Cancel",T("Cancel"),cancel);
        _retry = ButtonFor(T("Retry"),retry);
        _retry.FontSize = 13.5;
        _retry.Padding = new(9,5,9,5);
        _hide = IconButton("Close",T("Dismiss"),dismiss);
        _actions = new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center,
            Margin=new(7,0,0,0), Children = { _cancel,_retry,_hide } };
        DockPanel.SetDock(_actions,Dock.Right);
        root.Children.Add(_actions);
        var fill = new Border { Background=SystemParameters.HighContrast ? Ink("Text") : Texture("Trail",45,6),
            CornerRadius=new(3), Clip=_mask };
        _groove = new Border { Height=6, Background=Ink("Track"), CornerRadius=new(3), Child=fill, Margin=new(0,5,0,0) };
        _groove.SizeChanged += (_,_) => Progress();
        DockPanel.SetDock(_rate,Dock.Right);
        var heading = new DockPanel { Children = { _rate, _title } };
        var info = new StackPanel { VerticalAlignment=VerticalAlignment.Center, Children={heading,_subtitle,_groove} };
        root.Children.Add(info);
        Shell.Child = root;
        Shell.MouseLeftButtonUp += (_,_) =>
        {
            if (!Leaving && _job is { Stage:JobStage.Completed, SavedPath:{ } path }) { reveal(path); dismiss(); }
        };
        _timer.Tick += (_,_) => { _timer.Stop(); dismiss(); };
        MouseEnter += (_,_) => Pause();
        MouseLeave += (_,_) => Resume();
        IsVisibleChanged += (_,_) => { if (IsVisible) Resume(); else Pause(); };
        Closed += (_,_) => { _timer.Stop(); _mask.BeginAnimation(RectangleGeometry.RectProperty,null); };
    }

    private void Pause()
    {
        if (!_timer.IsEnabled) return;
        _timer.Stop();
        _left = _left > _clock.Elapsed ? _left - _clock.Elapsed : TimeSpan.FromMilliseconds(1);
    }

    private void Resume()
    {
        if (Leaving || !IsVisible || IsMouseOver || _timer.IsEnabled || _left <= TimeSpan.Zero) return;
        _clock.Restart();
        _timer.Interval = _left;
        _timer.Start();
    }

    private void Progress()
    {
        double width = _groove.ActualWidth;
        if (width <= 0 || _job == null || _groove.Visibility != Visibility.Visible) return;
        if (_job.Percent is double p && double.IsFinite(p))
        {
            if (_unknown) _mask.BeginAnimation(RectangleGeometry.RectProperty,null);
            _unknown = false;
            _mask.Rect = new Rect(0,0,width*Math.Clamp(p,0,100)/100,6);
        }
        else if (!_unknown)
        {
            _unknown = true;
            _mask.Rect = new Rect(width*.4,0,width*.2,6);
            if (Animate) _mask.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(
                new Rect(0,0,width*.2,6),new Rect(width*.8,0,width*.2,6),TimeSpan.FromMilliseconds(1050)) {
                    EasingFunction=new SineEase { EasingMode=EasingMode.EaseInOut },
                    RepeatBehavior=RepeatBehavior.Forever, AutoReverse=true
                });
        }
    }

    internal void Render(JobUpdate job)
    {
        bool first = _job == null, changed = _job?.Stage != job.Stage;
        _job = job;
        bool done = job.Stage == JobStage.Completed, failed = job.Stage == JobStage.Failed;
        _title.Foreground = failed ? Ink("Warning") : Ink("Text");
        _title.Text = T(job.Stage.ToString()) +
            (job.Percent is double p && !done ? $"  {Math.Clamp(p,0,100):0}%" : "");
        string details = TransferDetails(job);
        string name = job.FileName ?? job.Detail ?? T(job.Kind.ToString());
        if (failed) name = T(job.Error == DownloadError.Processing ? "ProcessingError" :
            (job.Error ?? DownloadError.Unknown).ToString());
        _subtitle.Text = name;
        _subtitle.ToolTip = details.Length == 0 ? name : name + "\n" + details;
        _subtitle.TextWrapping = failed ? TextWrapping.Wrap : TextWrapping.NoWrap;
        _subtitle.MaxHeight = 36;
        _subtitle.LineHeight = 17;
        _rate.Text = details.Split(" · ")[^1];
        _title.ToolTip = details.Length > 0 ? details : _title.Text;
        AutomationProperties.SetName(this,$"Snatch {_title.Text} {name} {details}".TrimEnd());
        _retry.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        _retry.Content = T("Retry");
        _cancel.Visibility = failed || done ? Visibility.Collapsed : Visibility.Visible;
        _cancel.ToolTip = T("Cancel");
        _hide.ToolTip = T("Dismiss");
        _actions.Visibility = done ? Visibility.Hidden : Visibility.Visible;
        _actions.Width = done ? 88 : double.NaN;
        _groove.Visibility = failed || done ? Visibility.Collapsed : Visibility.Visible;
        if (!done && !failed)
        {
            if (first) _symbol.Children.Add(Glyph("Downloads",26));
            Progress();
            return;
        }
        if (!changed) return;
        _mask.BeginAnimation(RectangleGeometry.RectProperty,null);
        _symbol.Children.Clear();
        _symbol.Children.Add(new Ellipse { Fill=Ink(failed ? "Warning" : "Olive") });
        var mark = Glyph(done ? "Check" : "Error",20,"Bead");
        _symbol.Children.Add(mark);
        if (done)
        {
            Shell.Cursor = System.Windows.Input.Cursors.Hand;
            Shell.ToolTip = T("Reveal");
            GrowSprout();
            if (Animate)
            {
                var stroke = (Path)((Canvas)mark.Child).Children[0];
                stroke.StrokeDashArray = new DoubleCollection { 14,14 };
                stroke.BeginAnimation(Shape.StrokeDashOffsetProperty,Motion.Ease(14,0,330));
            }
        }
        if (Animate && !first)
        {
            Shell.BeginAnimation(OpacityProperty,Motion.Ease(.5,1,Motion.Open));
            var rise = new TranslateTransform();
            Shell.RenderTransform = rise;
            rise.BeginAnimation(TranslateTransform.YProperty,Motion.Ease(5,0,Motion.Open));
        }
        _left = TimeSpan.FromMilliseconds(done ? 3650 : 15000);
        Resume();
    }

    private void GrowSprout()
    {
        foreach (var name in new[] { "BudStem","BudLeft","BudRight" })
        {
            var part = Plant(name,48,50,35,23,true,true);
            part.Effect = null;
            if (!Animate) continue;
            bool stem = name == "BudStem";
            part.RenderTransformOrigin = stem ? new(.38,.95) : new(.46,.53);
            var scale = new ScaleTransform();
            var turn = new RotateTransform();
            part.RenderTransform = new TransformGroup { Children={scale,turn} };
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,Motion.Ease(.03,1,stem ? 280 : Motion.Grow));
            if (!stem)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty,Motion.Ease(.04,1,Motion.Grow));
                turn.BeginAnimation(RotateTransform.AngleProperty,Motion.Ease(name=="BudLeft" ? 42 : -27,0,Motion.Grow));
                part.BeginAnimation(OpacityProperty,new DoubleAnimationUsingKeyFrames { KeyFrames = {
                    new LinearDoubleKeyFrame(0,TimeSpan.Zero),new LinearDoubleKeyFrame(0,TimeSpan.FromMilliseconds(130)),
                    new LinearDoubleKeyFrame(1,TimeSpan.FromMilliseconds(240)) }, FillBehavior=FillBehavior.Stop });
            }
        }
        Plant("Bank",115,42,15,14,true,true);
    }

    private static string TransferDetails(JobUpdate job)
    {
        if (job.Remaining is { } eta)
            return string.Format(T("Remaining"),eta.ToString(eta.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss"));
        if (job.Bytes <= 0 && job.BytesPerSecond <= 0) return "";
        static string Size(double b) => b switch
        {
            >= 1e9 => $"{b / 1e9:0.##} {T("GB")}",
            >= 1e6 => $"{b / 1e6:0.#} {T("MB")}",
            _ => $"{Math.Max(1,b / 1e3):0.#} {T("KB")}"
        };
        string detail = Size(job.Bytes);
        if (job.TotalBytes is > 0) detail += $" {T("Of")} {Size(job.TotalBytes.Value)}";
        if (job.BytesPerSecond > 0) detail += $" · {Size(job.BytesPerSecond)}/{T("Sec")}";
        return detail;
    }
}
