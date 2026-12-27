using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using ArchVision.Application.Localization;
using ArchVision.Desktop.ViewModels;
using ArchVision.Domain.Models;
using ArchVision.Domain.Enums;

namespace ArchVision.Desktop.Views;

public partial class GraphView : UserControl
{
    private const double NodeWidth = 188;
    private const double NodeHeight = 48;
    private const double ColumnSpacing = 272;
    private const double RowSpacing = 96;
    private const double CanvasPadding = 32;
    private const double VerticalLaneSpacing = 8;
    private readonly Dictionary<string, Button> buttons = new(StringComparer.Ordinal);
    private EdgeLayer? edges;
    private Route? hoveredRoute;
    private string? highlightedNode;
    private readonly Dictionary<(int Column, int Row), ArchitectureNode> cells = new();
    private NodeOverview? overview;
    private const double ZoomStep = 1.2;
    private readonly MatrixTransform graphTransform = new();
    private double zoom = 1;
    private Point offset;
    private bool autoFit = true;
    private IPointer? dragPointer;
    private Point dragOrigin;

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
        GraphCanvas.RenderTransform = graphTransform;
        ActualThemeVariantChanged += (_, _) =>
        {
            edges?.InvalidateVisual();
            overview?.InvalidateVisual();
        };
    }

    private IBrush GraphBrush(string key) => (IBrush)this.FindResource(ActualThemeVariant, key)!;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SnapshotProperty)
            DrawGraph();
        else if (change.Property == SelectedNodeProperty)
            UpdateSelection();
    }

    private (int Index, int Count, ArchitectureNode Node)? searchMatch;

    public void RefreshLanguage()
    {
        UpdateSearchLabels();
        hoveredRoute = null;
        ToolTip.SetTip(Viewport, null);
        // Recreate just the visible buttons. Keep the viewport, query and selection.
        foreach (var button in buttons.Values)
            GraphCanvas.Children.Remove(button);
        buttons.Clear();
        RefreshNodes();
    }

    private void UpdateSearchLabels()
    {
        TypeQuery.PlaceholderText = Snapshot?.Graph.Nodes.FirstOrDefault()?.Type == NodeType.Namespace
            ? Texts.Get("Namespace") : Texts.Get("TypeOrNamespace");
        if (searchMatch is { } result)
            SearchResult.Text = Texts.Get("Match", result.Index, result.Count, GraphLabels.Name(result.Node));
        else if (SearchResult.Text is not null)
            SearchResult.Text = Texts.Get("NoMatches");
    }

    private void DrawGraph()
    {
        var kind = Snapshot?.Graph.Nodes.FirstOrDefault()?.Type;
        TypeTools.IsVisible = kind is NodeType.Type or NodeType.Namespace;
        NamespaceLegend.IsVisible = kind == NodeType.Namespace;
        TypeLegend.IsVisible = kind == NodeType.Type;
        TypeQuery.Text = null;
        SearchResult.Text = null;
        searchMatch = null;
        UpdateSearchLabels();
        GraphCanvas.Children.Clear();
        buttons.Clear();
        cells.Clear();
        edges = null;
        overview = null;
        hoveredRoute = null;
        ToolTip.SetTip(Viewport, null);
        if (Snapshot is not { } snapshot || snapshot.Positions.Count == 0)
            return;

        var positions = snapshot.Positions.ToDictionary(
            entry => entry.Key,
            entry => new Point(CanvasPadding + ColumnSpacing * entry.Value.X, CanvasPadding + RowSpacing * entry.Value.Y),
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

        var occupiedVerticals = new Lanes();
        var occupiedHorizontals = new Lanes();

        var routes = new List<Route>(indexedEdges.Length);
        foreach (var item in indexedEdges)
        {
            var edge = item.Edge;
            var source = positions[edge.SourceId];
            var target = positions[edge.TargetId];
            var targetPort = (
                NodeId: edge.TargetId,
                IsRightSide: edge.SourceId != edge.TargetId && source.X == target.X);
            var sourcePort = (NodeId: edge.SourceId, IsRightSide: true);
            routes.Add(CreateRoute(edge, source, target, edgePortCounts[sourcePort], edgePortIndices[(item.Index, true)],
                edgePortCounts[targetPort], edgePortIndices[(item.Index, false)], targetPort.IsRightSide,
                occupiedVerticals, occupiedHorizontals));
        }

        edges = new EdgeLayer(this, routes) { Width = GraphCanvas.Width, Height = GraphCanvas.Height };
        GraphCanvas.Children.Add(edges);
        foreach (var node in snapshot.Graph.Nodes)
        {
            var cell = snapshot.Positions[node.Id];
            cells.Add(((int)cell.X, (int)cell.Y), node);
        }

        UpdateSelection();
        FitToViewport();
    }

    private Button CreateButton(ArchitectureNode node, Point position)
    {
        var button = new Button
        {
            ZIndex = 3,
            Width = NodeWidth,
            Height = NodeHeight,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var title = new TextBlock { Text = GraphLabels.Name(node), TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis };
        var layer = node.DisplayLayer;
        if (node.Type == NodeType.Namespace && node.Name.LastIndexOf('.') is var dot && dot > 0)
        {
            title.Text = node.Name[(dot + 1)..];
            layer = node.Name[..dot];
        }
        if (layer is { } layerName)
        {
            button.Content = new StackPanel
            {
                Children =
                {
                    title,
                    new TextBlock { Text = layerName, TextAlignment = TextAlignment.Center, FontSize = 11, Opacity = 0.8,
                        TextTrimming = TextTrimming.CharacterEllipsis },
                },
            };
        }
        else
            button.Content = title;
        button.Classes.Add("project");
        if (node.Type == NodeType.Project && Snapshot?.SingleGraphFile is null)
        {
            ToolTip.SetTip(button, Texts.Get("ProjectHint", node.Id));
            button.AddHandler(PointerPressedEvent, async (_, args) =>
            {
                if (args.ClickCount == 2 && args.GetCurrentPoint(button).Properties.IsLeftButtonPressed &&
                    DataContext is MainViewModel model)
                    await model.OpenTypesAsync(node);
            }, RoutingStrategies.Tunnel);
        }
        else
        {
            ToolTip.SetTip(button, node.Id);
        }
        button.Click += (_, _) =>
        {
            if (SelectedNode == node)
                UpdateSelection();
            else
                SetCurrentValue(SelectedNodeProperty, node);
        };
        Canvas.SetLeft(button, position.X);
        Canvas.SetTop(button, position.Y);
        button.Classes.Set("selected", node.Id == SelectedNode?.Id);
        return button;
    }

    private void SearchKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter)
        {
            FindNext(sender, args);
            args.Handled = true;
        }
    }

    private void FindNext(object? sender, RoutedEventArgs args)
    {
        searchMatch = null;
        var query = TypeQuery.Text?.Trim();
        if (Snapshot is null || string.IsNullOrEmpty(query))
        {
            SearchResult.Text = null;
            return;
        }

        var matches = Snapshot.Graph.Nodes.Where(node =>
            node.Id.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0)
        {
            SearchResult.Text = Texts.Get("NoMatches");
            return;
        }

        var index = (Array.FindIndex(matches, node => node == SelectedNode) + 1) % matches.Length;
        var match = matches[index];
        searchMatch = (index + 1, matches.Length, match);
        UpdateSearchLabels();
        SetCurrentValue(SelectedNodeProperty, match);
        var position = Position(match);
        autoFit = false;
        zoom = Math.Max(1, zoom);
        offset = ViewCenter - new Point(position.X + NodeWidth / 2,
            position.Y + NodeHeight / 2) * zoom;
        ApplyTransform();
    }

    private Point ViewCenter => new(Viewport.Bounds.Width / 2, Viewport.Bounds.Height / 2);

    private void FitToViewport()
    {
        autoFit = true;
        if (cells.Count == 0 || Viewport.Bounds.Width <= 0 || Viewport.Bounds.Height <= 0)
            return;

        zoom = Math.Min(1, Math.Min(Viewport.Bounds.Width / GraphCanvas.Width,
            Viewport.Bounds.Height / GraphCanvas.Height));
        offset = ViewCenter - new Point(GraphCanvas.Width, GraphCanvas.Height) * (zoom / 2);
        ApplyTransform();
    }

    private void ViewportResized(object? sender, SizeChangedEventArgs args)
    {
        if (autoFit)
            FitToViewport();
        else
        {
            offset += new Point(args.NewSize.Width - args.PreviousSize.Width,
                args.NewSize.Height - args.PreviousSize.Height) / 2;
            ApplyTransform();
        }
    }

    private void ApplyTransform()
    {
        graphTransform.Matrix = new Matrix(zoom, 0, 0, zoom, offset.X, offset.Y);
        RefreshNodes();
        ZoomLevel.Content = zoom < 0.01 ? "<1%" : $"{zoom * 100:0}%";
    }

    private void ZoomAt(Point anchor, double requestedZoom)
    {
        if (cells.Count == 0 || dragPointer is not null)
            return;

        var fit = Math.Min(Viewport.Bounds.Width / GraphCanvas.Width, Viewport.Bounds.Height / GraphCanvas.Height);
        var next = Math.Clamp(requestedZoom, Math.Min(0.1, fit), 4);
        if (next == zoom)
            return;

        // Keep the same point of the diagram under the cursor.
        autoFit = false;
        offset = anchor - (anchor - offset) * (next / zoom);
        zoom = next;
        ApplyTransform();
    }

    private void ZoomWithWheel(object? sender, PointerWheelEventArgs args)
    {
        ZoomAt(args.GetPosition(Viewport), zoom * Math.Pow(ZoomStep, args.Delta.Y));
        args.Handled = true;
    }

    private void ZoomIn(object? sender, RoutedEventArgs args) => ZoomAt(ViewCenter, zoom * ZoomStep);
    private void ZoomOut(object? sender, RoutedEventArgs args) => ZoomAt(ViewCenter, zoom / ZoomStep);
    private void ResetZoom(object? sender, RoutedEventArgs args) => ZoomAt(ViewCenter, 1);
    private void FitGraph(object? sender, RoutedEventArgs args) => FitToViewport();

    private void StartPan(object? sender, PointerPressedEventArgs args)
    {
        if (dragPointer is not null || args.Source != Viewport || !args.GetCurrentPoint(Viewport).Properties.IsLeftButtonPressed)
            return;

        var position = args.GetPosition(GraphCanvas);
        if (overview is not null && NodeAt(position) is { } node)
        {
            if (SelectedNode == node)
                UpdateSelection();
            else
                SetCurrentValue(SelectedNodeProperty, node);
            if (args.ClickCount == 2 && node.Type == NodeType.Project && Snapshot?.SingleGraphFile is null && DataContext is MainViewModel model)
                _ = model.OpenTypesAsync(node);
            args.Handled = true;
            return;
        }

        dragOrigin = args.GetPosition(null) - offset;
        dragPointer = args.Pointer;
        dragPointer.Capture(Viewport);
        args.Handled = true;
    }

    private void Pan(object? sender, PointerEventArgs args)
    {
        if (dragPointer is null)
        {
            UpdateTooltip(args.GetPosition(GraphCanvas));
            return;
        }
        if (args.Pointer != dragPointer)
            return;

        autoFit = false;
        offset = args.GetPosition(null) - dragOrigin;
        ApplyTransform();
    }

    private void EndPan(object? sender, PointerReleasedEventArgs args)
    {
        if (args.Pointer == dragPointer)
            args.Pointer.Capture(null);
    }

    private void CaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        if (args.Pointer != dragPointer)
            return;

        dragPointer = null;
    }

    private void UpdateSelection()
    {
        if (highlightedNode is not null && buttons.TryGetValue(highlightedNode, out var previous))
            previous.Classes.Remove("selected");
        highlightedNode = SelectedNode?.Id;
        if (highlightedNode is not null && buttons.TryGetValue(highlightedNode, out var current))
            current.Classes.Add("selected");
        overview?.InvalidateVisual();
        edges?.SelectNode(highlightedNode);
    }

    private static double GetEdgeOffset(int count, int index) => NodeHeight / count * (index + 0.5);

    private sealed class Lanes
    {
        private readonly Dictionary<double, List<(double Start, double End)>> segments = new();

        public double Reserve(double preferred, double min, double max, double from, double to)
        {
            if (from == to)
                return preferred;

            var start = Math.Min(from, to);
            var end = Math.Max(from, to);
            // All lane coordinates lie on a two-pixel grid. Only inspect segments in this lane.
            foreach (var spacing in new[] { VerticalLaneSpacing, 2.0 })
            {
                for (var delta = 0d; delta <= max - min; delta += spacing)
                {
                    if (TryReserve(preferred + delta))
                        return preferred + delta;
                    if (delta > 0 && TryReserve(preferred - delta))
                        return preferred - delta;
                }
            }

            return preferred;

            bool TryReserve(double coordinate)
            {
                if (coordinate < min || coordinate > max)
                    return false;
                if (!segments.TryGetValue(coordinate, out var lane))
                    segments[coordinate] = lane = [];
                if (lane.Any(segment => start < segment.End && end > segment.Start))
                    return false;
                lane.Add((start, end));
                return true;
            }
        }
    }

    private Route CreateRoute(
        ArchitectureEdge edge,
        Point source,
        Point target,
        int sourceEdgeCount,
        int sourceEdgeIndex,
        int targetEdgeCount,
        int targetEdgeIndex,
        bool targetOnRightSide,
        Lanes occupiedVerticals,
        Lanes occupiedHorizontals)
    {
        var start = source + new Point(NodeWidth, GetEdgeOffset(sourceEdgeCount, sourceEdgeIndex));
        Point[] points;
        var end = target + new Point(targetOnRightSide ? NodeWidth : 0,
            GetEdgeOffset(targetEdgeCount, targetEdgeIndex));
        if (targetOnRightSide || target.X == source.X + ColumnSpacing)
        {
            // Reserve the entire bend so another edge cannot share part of its vertical run.
            var preferredX = targetOnRightSide ? start.X + 20 : (start.X + end.X) / 2;
            var bend = occupiedVerticals.Reserve(preferredX,
                start.X + 12, source.X + ColumnSpacing - 12, start.Y, end.Y);
            points = [start, new Point(bend, start.Y), new Point(bend, end.Y), end];
        }
        else
        {
            // Route long connections in the nearest gap between rows.
            var gap = source.Y < target.Y ? source.Y + NodeHeight + 24 : source.Y - 24;
            var routeY = occupiedHorizontals.Reserve(gap,
                Math.Max(4, gap - 18), gap + 18, Math.Min(start.X, end.X) - 20, Math.Max(start.X, end.X) + 20);
            var sourceLane = occupiedVerticals.Reserve(start.X + 16,
                source.X + NodeWidth + 2, source.X + ColumnSpacing - 2, start.Y, routeY);
            var targetLane = occupiedVerticals.Reserve(end.X - 14,
                Math.Max(1, target.X - ColumnSpacing + NodeWidth + 2), target.X - 2, routeY, end.Y);
            points = [start, new Point(sourceLane, start.Y), new Point(sourceLane, routeY),
                new Point(targetLane, routeY), new Point(targetLane, end.Y), end];
        }

        GraphCanvas.Width = Math.Max(GraphCanvas.Width, points.Max(point => point.X) + CanvasPadding);
        return new Route(edge, points);
    }
}
