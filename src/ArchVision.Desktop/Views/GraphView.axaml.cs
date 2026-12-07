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
    private const double VerticalLaneSpacing = 6;
    private const double VerticalLaneClearance = 1.5;
    private static readonly IBrush EdgeBrush = new SolidColorBrush(Color.Parse("#9CB7D2"));
    private static readonly IBrush SelectedEdgeBrush = new SolidColorBrush(Color.Parse("#E5484D"));
    private static readonly IBrush EdgeHitBrush = new SolidColorBrush(Color.Parse("#00000000"));
    private readonly Dictionary<string, Button> buttons = new(StringComparer.Ordinal);
    private readonly List<(ArchitectureEdge Edge, Polyline Line, Polygon Arrow)> edgeVisuals = [];
    private ArchitectureEdge? selectedEdge;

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
        edgeVisuals.Clear();
        if (Snapshot is not { } snapshot || snapshot.Positions.Count == 0)
            return;

        var routePadding = CanvasPadding + (snapshot.Graph.Edges.Count + 1) * VerticalLaneSpacing;
        var positions = snapshot.Positions.ToDictionary(
            entry => entry.Key,
            entry => new Point(CanvasPadding + ColumnSpacing * entry.Value.X, routePadding + RowSpacing * entry.Value.Y),
            StringComparer.Ordinal);
        GraphCanvas.Width = positions.Values.Max(point => point.X) + NodeWidth + 2 * CanvasPadding;
        GraphCanvas.Height = positions.Values.Max(point => point.Y) + NodeHeight + CanvasPadding;

        var indexedEdges = snapshot.Graph.Edges
            .Select((edge, index) => (Edge: edge, Index: index))
            .ToArray();
        var edgePortCounts = new Dictionary<(string NodeId, bool IsRightSide), int>();
        var edgePortIndices = new Dictionary<(int EdgeIndex, bool IsSource), int>();
        var edgePorts = indexedEdges.SelectMany(item =>
        {
            var source = positions[item.Edge.SourceId];
            var target = positions[item.Edge.TargetId];
            var targetOnRightSide = item.Edge.SourceId != item.Edge.TargetId && source.X == target.X;
            return new[]
            {
                (item.Index, IsSource: true, NodeId: item.Edge.SourceId, IsRightSide: true,
                    NeighborId: item.Edge.TargetId),
                (item.Index, IsSource: false, NodeId: item.Edge.TargetId, IsRightSide: targetOnRightSide,
                    NeighborId: item.Edge.SourceId),
            };
        }).ToArray();
        foreach (var group in edgePorts.GroupBy(port => (port.NodeId, port.IsRightSide)))
        {
            var ordered = group
                .OrderBy(port => positions[port.NeighborId].Y)
                .ThenBy(port => positions[port.NeighborId].X)
                .ThenBy(port => port.NeighborId, StringComparer.Ordinal)
                .ThenBy(port => port.Index);
            edgePortCounts[group.Key] = group.Count();
            var portIndex = 0;
            foreach (var port in ordered)
                edgePortIndices[(port.Index, port.IsSource)] = portIndex++;
        }

        var occupiedVerticals = new List<(double X, double Top, double Bottom)>();
        var occupiedHorizontals = new List<(double Y, double Left, double Right)>();

        foreach (var item in indexedEdges)
        {
            var edge = item.Edge;
            var source = positions[edge.SourceId];
            var target = positions[edge.TargetId];
            var targetPort = (
                NodeId: edge.TargetId,
                IsRightSide: edge.SourceId != edge.TargetId && source.X == target.X);
            var sourcePort = (NodeId: edge.SourceId, IsRightSide: true);
            AddEdge(edge, source, target, edgePortCounts[sourcePort], edgePortIndices[(item.Index, true)],
                edgePortCounts[targetPort], edgePortIndices[(item.Index, false)], targetPort.IsRightSide,
                occupiedVerticals, occupiedHorizontals, routePadding);
        }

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
        UpdateEdgeSelection();
    }

    private void UpdateSelection()
    {
        foreach (var (id, button) in buttons)
            button.Classes.Set("selected", id == SelectedNode?.Id);
    }

    private void UpdateEdgeSelection()
    {
        foreach (var (edge, line, arrow) in edgeVisuals)
        {
            var brush = ReferenceEquals(edge, selectedEdge) ? SelectedEdgeBrush : EdgeBrush;
            line.Stroke = brush;
            arrow.Fill = brush;
        }
    }

    private static double GetEdgeOffset(int count, int index) => NodeHeight / count * (index + 0.5);

    private static double ReserveHorizontalLane(
        List<(double Y, double Left, double Right)> occupied,
        double preferredY,
        double minY,
        double maxY,
        double startX,
        double endX)
    {
        var left = Math.Min(startX, endX);
        var right = Math.Max(startX, endX);
        bool IsAvailable(double y) => !occupied.Any(line =>
            Math.Abs(line.Y - y) < VerticalLaneClearance && left < line.Right && right > line.Left);

        foreach (var spacing in new[] { VerticalLaneSpacing, 2.0 })
        {
            var maxSteps = (int)Math.Ceiling((maxY - minY) / spacing);
            for (var step = 0; step <= maxSteps; step++)
            {
                var offset = step * spacing;
                var below = preferredY + offset;
                if (below >= minY && below <= maxY && IsAvailable(below))
                {
                    occupied.Add((below, left, right));
                    return below;
                }

                var above = preferredY - offset;
                if (step > 0 && above >= minY && above <= maxY && IsAvailable(above))
                {
                    occupied.Add((above, left, right));
                    return above;
                }
            }
        }

        occupied.Add((preferredY, left, right));
        return preferredY;
    }

    private static double ReserveVerticalLane(
        List<(double X, double Top, double Bottom)> occupied,
        double preferredX,
        double minX,
        double maxX,
        double startY,
        double endY)
    {
        var top = Math.Min(startY, endY);
        var bottom = Math.Max(startY, endY);
        if (top == bottom)
            return preferredX;

        bool IsAvailable(double x) => !occupied.Any(line =>
            Math.Abs(line.X - x) < VerticalLaneClearance && top < line.Bottom && bottom > line.Top);

        foreach (var spacing in new[] { VerticalLaneSpacing, 2.0 })
        {
            var maxSteps = (int)Math.Ceiling((maxX - minX) / spacing);
            for (var step = 0; step <= maxSteps; step++)
            {
                var offset = step * spacing;
                var right = preferredX + offset;
                if (right >= minX && right <= maxX && IsAvailable(right))
                {
                    occupied.Add((right, top, bottom));
                    return right;
                }

                var left = preferredX - offset;
                if (step > 0 && left >= minX && left <= maxX && IsAvailable(left))
                {
                    occupied.Add((left, top, bottom));
                    return left;
                }
            }
        }

        occupied.Add((preferredX, top, bottom));
        return preferredX;
    }

    private void AddEdge(
        ArchitectureEdge edge,
        Point source,
        Point target,
        int sourceEdgeCount,
        int sourceEdgeIndex,
        int targetEdgeCount,
        int targetEdgeIndex,
        bool targetOnRightSide,
        List<(double X, double Top, double Bottom)> occupiedVerticals,
        List<(double Y, double Left, double Right)> occupiedHorizontals,
        double routePadding)
    {
        var start = source + new Point(NodeWidth, GetEdgeOffset(sourceEdgeCount, sourceEdgeIndex));
        Point[] points;
        if (source == target)
        {
            var end = target + new Point(0, GetEdgeOffset(targetEdgeCount, targetEdgeIndex));
            var routeY = ReserveHorizontalLane(occupiedHorizontals, CanvasPadding / 2,
                CanvasPadding / 2, routePadding - 8, start.X, end.X);
            var sourceLane = ReserveVerticalLane(occupiedVerticals, start.X + 20,
                source.X + NodeWidth + 2, source.X + ColumnSpacing - 2, start.Y, routeY);
            var targetLane = ReserveVerticalLane(occupiedVerticals, end.X - 14,
                Math.Max(1, target.X - ColumnSpacing + NodeWidth + 2), target.X - 2, routeY, end.Y);
            points = [start, new Point(sourceLane, start.Y), new Point(sourceLane, routeY),
                new Point(targetLane, routeY), new Point(targetLane, end.Y), end];
        }
        else if (target.X == source.X + ColumnSpacing)
        {
            var end = target + new Point(0, GetEdgeOffset(targetEdgeCount, targetEdgeIndex));
            var routeY = ReserveHorizontalLane(occupiedHorizontals, (start.Y + end.Y) / 2,
                0, GraphCanvas.Height, start.X, end.X);
            var sourceLane = ReserveVerticalLane(occupiedVerticals, start.X + 16,
                source.X + NodeWidth + 2, target.X - 2, start.Y, routeY);
            var targetLane = ReserveVerticalLane(occupiedVerticals, end.X - 16,
                source.X + NodeWidth + 2, target.X - 2, routeY, end.Y);
            points = [start, new Point(sourceLane, start.Y), new Point(sourceLane, routeY),
                new Point(targetLane, routeY), new Point(targetLane, end.Y), end];
        }
        else if (targetOnRightSide)
        {
            var end = target + new Point(NodeWidth, GetEdgeOffset(targetEdgeCount, targetEdgeIndex));
            var routeY = ReserveHorizontalLane(occupiedHorizontals, (start.Y + end.Y) / 2,
                0, GraphCanvas.Height, start.X, end.X);
            var sourceLane = ReserveVerticalLane(occupiedVerticals, start.X + 20,
                source.X + NodeWidth + 2, source.X + ColumnSpacing - 2, start.Y, routeY);
            var targetLane = ReserveVerticalLane(occupiedVerticals, end.X + 20,
                target.X + NodeWidth + 2, target.X + ColumnSpacing - 2, routeY, end.Y);
            points = [start, new Point(sourceLane, start.Y), new Point(sourceLane, routeY),
                new Point(targetLane, routeY), new Point(targetLane, end.Y), end];
        }
        else
        {
            var end = target + new Point(0, GetEdgeOffset(targetEdgeCount, targetEdgeIndex));
            var routeY = ReserveHorizontalLane(occupiedHorizontals, CanvasPadding / 2,
                CanvasPadding / 2, routePadding - 8, start.X, end.X);
            var sourceLane = ReserveVerticalLane(occupiedVerticals, start.X + 16,
                source.X + NodeWidth + 2, source.X + ColumnSpacing - 2, start.Y, routeY);
            var targetLane = ReserveVerticalLane(occupiedVerticals, end.X - 14,
                Math.Max(1, target.X - ColumnSpacing + NodeWidth + 2), target.X - 2, routeY, end.Y);
            points = [start, new Point(sourceLane, start.Y), new Point(sourceLane, routeY),
                new Point(targetLane, routeY), new Point(targetLane, end.Y), end];
        }

        var last = points[^1];
        var direction = last - points[^2];
        var length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        var arrowBase = last - direction / length * 9;
        var normal = new Point(-direction.Y / length * 4, direction.X / length * 4);
        var line = new Polyline { Points = points, Stroke = EdgeBrush, StrokeThickness = 1.5 };
        var arrow = new Polygon { Points = [last, arrowBase + normal, arrowBase - normal], Fill = EdgeBrush };
        var hitTarget = new Polyline
        {
            Points = points,
            Stroke = EdgeHitBrush,
            StrokeThickness = 12,
            IsHitTestVisible = true,
        };
        hitTarget.PointerPressed += (_, eventArgs) =>
        {
            selectedEdge = ReferenceEquals(selectedEdge, edge) ? null : edge;
            UpdateEdgeSelection();
            eventArgs.Handled = true;
        };

        GraphCanvas.Children.Add(line);
        GraphCanvas.Children.Add(arrow);
        GraphCanvas.Children.Add(hitTarget);
        edgeVisuals.Add((edge, line, arrow));
    }
}
