using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using ArchVision.Desktop.ViewModels;
using ArchVision.Domain.Models;

namespace ArchVision.Desktop.Views;

public partial class GraphView : UserControl
{
    private const double NodeWidth = 188;
    private const double NodeHeight = 48;
    private const double ColumnSpacing = 272;
    private const double RowSpacing = 96;
    private const double CanvasPadding = 32;
    private static readonly IBrush EdgeBrush = new SolidColorBrush(Color.Parse("#9CB7D2"));
    private readonly Dictionary<string, Button> buttons = new(StringComparer.Ordinal);

    public static readonly StyledProperty<GraphSnapshot?> SnapshotProperty =
        AvaloniaProperty.Register<GraphView, GraphSnapshot?>(nameof(Snapshot));

    public static readonly StyledProperty<ArchitectureNode?> SelectedNodeProperty =
        AvaloniaProperty.Register<GraphView, ArchitectureNode?>(nameof(SelectedNode));

    public GraphSnapshot? Snapshot
    {
        get => GetValue(SnapshotProperty);
        set => SetValue(SnapshotProperty, value);
    }

    public ArchitectureNode? SelectedNode
    {
        get => GetValue(SelectedNodeProperty);
        set => SetValue(SelectedNodeProperty, value);
    }

    public GraphView()
    {
        InitializeComponent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SnapshotProperty)
            DrawGraph();
        else if (change.Property == SelectedNodeProperty)
            UpdateSelection();
    }

    private void DrawGraph()
    {
        GraphCanvas.Children.Clear();
        buttons.Clear();
        if (Snapshot is not { } snapshot || snapshot.Positions.Count == 0)
            return;

        var positions = snapshot.Positions.ToDictionary(
            entry => entry.Key,
            entry => new Point(CanvasPadding + ColumnSpacing * entry.Value.X, CanvasPadding + RowSpacing * entry.Value.Y),
            StringComparer.Ordinal);
        GraphCanvas.Width = positions.Values.Max(point => point.X) + NodeWidth + 2 * CanvasPadding;
        GraphCanvas.Height = positions.Values.Max(point => point.Y) + NodeHeight + CanvasPadding;

        foreach (var edge in snapshot.Graph.Edges)
            AddEdge(positions[edge.SourceId], positions[edge.TargetId]);

        foreach (var node in snapshot.Graph.Nodes)
        {
            var button = new Button
            {
                Width = NodeWidth,
                Height = NodeHeight,
                Content = new TextBlock { Text = node.Name, TextTrimming = TextTrimming.CharacterEllipsis },
            };
            button.Classes.Add("project");
            ToolTip.SetTip(button, node.Id);
            button.Click += (_, _) => SetCurrentValue(SelectedNodeProperty, node);
            var position = positions[node.Id];
            Canvas.SetLeft(button, position.X);
            Canvas.SetTop(button, position.Y);
            GraphCanvas.Children.Add(button);
            buttons.Add(node.Id, button);
        }

        UpdateSelection();
    }

    private void UpdateSelection()
    {
        foreach (var (id, button) in buttons)
            button.Classes.Set("selected", id == SelectedNode?.Id);
    }

    private void AddEdge(Point source, Point target)
    {
        var start = source + new Point(NodeWidth, NodeHeight / 2);
        Point[] points;
        if (source == target)
        {
            var end = target + new Point(NodeWidth / 2, 0);
            points = [start, new Point(start.X + 20, start.Y), new Point(start.X + 20, end.Y - 14),
                new Point(end.X, end.Y - 14), end];
        }
        else if (target.X == source.X + ColumnSpacing)
        {
            var end = target + new Point(0, NodeHeight / 2);
            var middle = (start.X + end.X) / 2;
            points = [start, new Point(middle, start.Y), new Point(middle, end.Y), end];
        }
        else if (target.X == source.X)
        {
            var end = target + new Point(NodeWidth, NodeHeight / 2);
            var bend = start.X + 26;
            points = [start, new Point(bend, start.Y), new Point(bend, end.Y), end];
        }
        else
        {
            var end = target + new Point(0, NodeHeight / 2);
            const double RouteY = CanvasPadding / 2;
            points = [start, new Point(start.X + 16, start.Y), new Point(start.X + 16, RouteY),
                new Point(end.X - 14, RouteY), new Point(end.X - 14, end.Y), end];
        }

        var last = points[^1];
        var direction = last - points[^2];
        var length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        var arrowBase = last - direction / length * 9;
        var normal = new Point(-direction.Y / length * 4, direction.X / length * 4);
        GraphCanvas.Children.Add(new Polyline { Points = points, Stroke = EdgeBrush, StrokeThickness = 1.5 });
        GraphCanvas.Children.Add(new Polygon { Points = [last, arrowBase + normal, arrowBase - normal], Fill = EdgeBrush });
    }
}
