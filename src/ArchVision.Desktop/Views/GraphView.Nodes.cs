using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ArchVision.Domain.Models;
using ArchVision.Desktop.ViewModels;

namespace ArchVision.Desktop.Views;

public partial class GraphView
{
    private Point Position(ArchitectureNode node)
    {
        var cell = Snapshot!.Positions[node.Id];
        return new Point(CanvasPadding + ColumnSpacing * cell.X, CanvasPadding + RowSpacing * cell.Y);
    }

    private ArchitectureNode? NodeAt(Point point)
    {
        var column = (int)Math.Floor((point.X - CanvasPadding) / ColumnSpacing);
        var row = (int)Math.Floor((point.Y - CanvasPadding) / RowSpacing);
        return cells.TryGetValue((column, row), out var node) &&
            new Rect(Position(node), new Size(NodeWidth, NodeHeight)).Contains(point) ? node : null;
    }

    private void RefreshNodes()
    {
        if (cells.Count == 0)
            return;

        var viewport = new Rect(-offset.X / zoom, -offset.Y / zoom,
            Viewport.Bounds.Width / zoom, Viewport.Bounds.Height / zoom);
        // At overview scale text would be less than four pixels high.
        var compact = zoom < 0.28 && cells.Count > 100;
        edges?.SetViewport(viewport);
        if (compact)
        {
            if (overview is not null)
                return;
            foreach (var button in buttons.Values)
                GraphCanvas.Children.Remove(button);
            buttons.Clear();
            overview = new NodeOverview(this) { Width = GraphCanvas.Width, Height = GraphCanvas.Height, IsHitTestVisible = false };
            GraphCanvas.Children.Add(overview);
            return;
        }

        if (overview is not null)
        {
            GraphCanvas.Children.Remove(overview);
            overview = null;
        }

        // Include a margin so small pans can reuse the same buttons.
        var visible = viewport.Inflate(96);
        foreach (var (id, button) in buttons.ToArray())
        {
            if (visible.Intersects(new Rect(Canvas.GetLeft(button), Canvas.GetTop(button), NodeWidth, NodeHeight)))
                continue;
            GraphCanvas.Children.Remove(button);
            buttons.Remove(id);
        }

        var firstColumn = Math.Max(0, (int)Math.Floor((visible.Left - CanvasPadding) / ColumnSpacing));
        var firstRow = Math.Max(0, (int)Math.Floor((visible.Top - CanvasPadding) / RowSpacing));
        for (var column = firstColumn; column * ColumnSpacing + CanvasPadding <= Math.Min(visible.Right, GraphCanvas.Width); column++)
        {
            for (var row = firstRow; row * RowSpacing + CanvasPadding <= Math.Min(visible.Bottom, GraphCanvas.Height); row++)
            {
                if (!cells.TryGetValue((column, row), out var node) || buttons.ContainsKey(node.Id))
                    continue;
                var position = Position(node);
                if (!visible.Intersects(new Rect(position, new Size(NodeWidth, NodeHeight))))
                    continue;
                var button = CreateButton(node, position);
                buttons.Add(node.Id, button);
                GraphCanvas.Children.Add(button);
            }
        }
    }

    private void UpdateTooltip(Point point)
    {
        var node = NodeAt(point);
        var route = node is null ? edges?.Hit(point) : null;
        if (hoveredRoute == route && node is null && route is not null)
            return;
        hoveredRoute = route;
        string? text = overview is null ? null : node?.Id;
        if (route is not null)
        {
            var edge = route.Edge;
            text = edge.Dependencies is { } dependencies
                ? $"{edge.SourceId} → {edge.TargetId} · Связей типов — {dependencies.Count}"
                : TypeTools.IsVisible
                ? $"{edge.SourceId} → {edge.TargetId} ({GraphLabels.Dependency(edge.Type)})"
                : $"{Path.GetFileNameWithoutExtension(edge.SourceId)} → {Path.GetFileNameWithoutExtension(edge.TargetId)}";
        }
        if (!Equals(ToolTip.GetTip(Viewport), text))
            ToolTip.SetTip(Viewport, text);
    }

    private sealed class NodeOverview(GraphView owner) : Control
    {
        private static readonly IBrush Fill = new SolidColorBrush(Color.Parse("#294665"));
        private static readonly Pen BorderPen = new(new SolidColorBrush(Color.Parse("#8BB0D4")), 3);
        private static readonly Pen SelectedPen = new(new SolidColorBrush(Color.Parse("#9CD7FF")), 6);

        public override void Render(DrawingContext context)
        {
            foreach (var node in owner.cells.Values)
            {
                var bounds = new Rect(owner.Position(node), new Size(NodeWidth, NodeHeight));
                context.DrawRectangle(Fill, node.Id == owner.highlightedNode ? SelectedPen : BorderPen, bounds, 8, 8);
            }
        }
    }
}
