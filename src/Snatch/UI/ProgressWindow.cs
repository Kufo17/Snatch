using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Snatch.Downloads;
using static Snatch.Localization.Strings;

namespace Snatch.UI;

internal sealed class ProgressWindow : GlassWindow
{
    private readonly TextBlock _title = Label("",15.5,"Text",true);
    private readonly TextBlock _subtitle = Label("",13,"Muted");
    private readonly Ellipse _ring = new() { Width = 39, Height = 39, StrokeThickness = 3.5,
        StrokeDashCap = PenLineCap.Round, RenderTransformOrigin = new(0.5,0.5) };
    private readonly RotateTransform _rotation = new(-90);
    private readonly Ellipse _track = new() { Width = 39, Height = 39, StrokeThickness = 3.5, Stroke = Ink("Input") };
    private readonly Grid _ringHost = new() { Width = 46, Height = 46, Margin = new(0,0,12,0) };
    private readonly Button _cancel, _retry, _next;
    private bool _spinning;
    private Guid? _lastJob;
    private double? _lastPercent;

    public ProgressWindow(Action dismiss, Action cancel, Action retry, Action next) : base(384,82,passive:true)
    {
        var root = new DockPanel { Margin = new(13,3,8,3) };
        _ringHost.Children.Add(_track);
        _track.Fill = Ink("Panel");
        _ring.RenderTransform = _rotation;
        _ringHost.Children.Add(_ring);
        root.Children.Add(_ringHost);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        _cancel = IconButton("Cancel", T("Cancel"), cancel);
        _retry = IconButton("Retry", T("Retry"), retry);
        _next = IconButton("Next", T("Next"), next);
        actions.Children.Add(_next); actions.Children.Add(_cancel); actions.Children.Add(_retry);
        actions.Children.Add(IconButton("Close",T("Dismiss"),dismiss));
        DockPanel.SetDock(actions,Dock.Right); root.Children.Add(actions);
        _subtitle.Margin = new(0,3,0,0);
        _subtitle.TextWrapping = TextWrapping.Wrap; _subtitle.MaxHeight = 51;
        _subtitle.LineHeight = 17;
        root.Children.Add(new StackPanel { VerticalAlignment=VerticalAlignment.Center, Children={_title,_subtitle} });
        Shell.Child = root;
    }

    public void Render(JobUpdate job, int index, int count)
    {
        var stage = job.Stage;
        bool done = stage == JobStage.Completed, failed = stage == JobStage.Failed;
        _title.Foreground = failed ? Ink("Warning") : Ink("Text");
        _title.Text = T(stage.ToString()) + (job.Percent is double p && !done ? $"  {Math.Clamp(p, 0, 100):0}%" : "");
        string detail = job.Detail ?? "";
        static string Size(double bytes) => bytes switch
        {
            >= 1e9 => $"{bytes / 1e9:0.##} {T("GB")}",
            >= 1e6 => $"{bytes / 1e6:0.#} {T("MB")}",
            _ => $"{Math.Max(1, bytes / 1e3):0.#} {T("KB")}"
        };
        if (job.Bytes > 0 || job.BytesPerSecond > 0)
        {
            detail = Size(job.Bytes);
            if (job.TotalBytes is > 0) detail += $" {T("Of")} {Size(job.TotalBytes.Value)}";
            if (job.BytesPerSecond > 0) detail += $" · {Size(job.BytesPerSecond)}/{T("Sec")}";
        }
        if (failed) detail = T(job.Error == DownloadError.Processing ? "ProcessingError" : (job.Error ?? DownloadError.Unknown).ToString());
        if (job.Remaining is { } eta)
        {
            string clock = eta.TotalHours >= 1
                ? $"{(int)eta.TotalHours}:{eta.Minutes:00}:{eta.Seconds:00}"
                : $"{eta.Minutes}:{eta.Seconds:00}";
            detail = string.Format(T("Remaining"), clock);
        }
        if (string.IsNullOrEmpty(detail) && !done) detail = T(job.Kind.ToString());
        if (count > 1) detail = $"{index + 1}/{count}  ·  {detail}";
        _subtitle.Text = detail; _subtitle.ToolTip = detail;
        _subtitle.Visibility = detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this,$"Snatch {_title.Text} {detail}");
        _next.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _retry.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        _cancel.Visibility = failed || done ? Visibility.Collapsed : Visibility.Visible;
        bool spin = job.Percent == null && !done && !failed && Animate;
        if (_spinning != spin)
        {
            _spinning = spin;
            _rotation.BeginAnimation(RotateTransform.AngleProperty, spin
                ? new DoubleAnimation(-90,270,TimeSpan.FromMilliseconds(950)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        }
        if (_ringHost.Children.Count > 2) _ringHost.Children.RemoveAt(2);
        string tint = failed ? "Warning" : done ? "Success" : "Progress";
        _ring.Stroke = Ink(tint);
        if (done || failed)
        {
            _ring.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
            _ring.StrokeDashArray = null;
            var symbol = Glyph(done ? "Check" : "Error", 22, tint);
            _ringHost.Children.Add(symbol);
            if (Animate)
            {
                symbol.RenderTransformOrigin = new(.5, .5);
                var zoom = new ScaleTransform();
                symbol.RenderTransform = zoom;
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty, GlassMotion.Spring(.65, 1, 265));
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty, GlassMotion.Spring(.65, 1, 265));
            }
        }
        else
        {
            double arc = Math.PI * (_ring.Width - _ring.StrokeThickness) / _ring.StrokeThickness;
            if (_ring.StrokeDashArray is not {Count: 2}) _ring.StrokeDashArray = new DoubleCollection { arc, arc };
            double from = _ring.StrokeDashOffset;
            double to = arc * (1 - Math.Clamp(job.Percent ?? 29, 0, 100) / 100);
            bool advance = Animate && _lastJob == job.Id && job.Percent > _lastPercent;
            _ring.StrokeDashOffset = to;
            _ring.BeginAnimation(Shape.StrokeDashOffsetProperty, advance
                ? new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(170))
                    { EasingFunction = new QuadraticEase(), FillBehavior = FillBehavior.Stop }
                : null);
        }
        _lastJob = job.Id;
        _lastPercent = job.Percent;
    }
}
