using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ArchVision.Domain.Models;

namespace ArchVision.Desktop.Views;

public partial class GraphView
{
    private sealed record Route(ArchitectureEdge Edge, Point[] Points);

    // One retained drawing for the graph instead of three Avalonia controls per edge.
    private sealed class EdgeLayer : Control
    {
        private readonly Dictionary<string, List<Route>> incident = new(StringComparer.Ordinal);
        private readonly Dictionary<int, List<Route>> horizontal = new();
        private readonly Dictionary<int, List<Route>> vertical = new();
        private readonly List<Route> routes;
        private readonly bool dense;
        private readonly GraphView owner;
        private (StreamGeometry Lines, StreamGeometry Arrows)? background;
        private Rect cachedBounds;
        private string? selectedId;

        public EdgeLayer(GraphView owner, List<Route> routes)
        {
            this.owner = owner;
            this.routes = routes;
            IsHitTestVisible = false;
            foreach (var route in routes)
            {
                Index(incident, route.Edge.SourceId, route);
                Index(incident, route.Edge.TargetId, route);
                var points = route.Points;
                for (var i = 1; i < points.Length; i++)
                {
                    if (points[i].X == points[i - 1].X)
                        Index(vertical, Bucket(points[i].X), route);
                    else
                        Index(horizontal, Bucket(points[i].Y), route);
                }
            }

            dense = routes.Count > 500;
        }

        private static int Bucket(double coordinate) => (int)Math.Floor(coordinate / 12);

        private static void Index<TKey>(Dictionary<TKey, List<Route>> index, TKey key, Route route) where TKey : notnull
        {
            if (!index.TryGetValue(key, out var entries))
                index[key] = entries = [];
            entries.Add(route);
        }

        public Route? Hit(Point point)
        {
            Route? result = null;
            var nearest = 4.01;
            Check(horizontal, point.Y);
            Check(vertical, point.X);
            return result;

            void Check(Dictionary<int, List<Route>> index, double coordinate)
            {
                for (var key = Bucket(coordinate - 4); key <= Bucket(coordinate + 4); key++)
                {
                    if (!index.TryGetValue(key, out var candidates))
                        continue;
                    foreach (var candidate in candidates)
                    {
                        var points = candidate.Points;
                        for (var i = 1; i < points.Length; i++)
                        {
                            var a = points[i - 1];
                            var b = points[i];
                            var dx = Math.Max(Math.Min(a.X, b.X) - point.X, point.X - Math.Max(a.X, b.X));
                            var dy = Math.Max(Math.Min(a.Y, b.Y) - point.Y, point.Y - Math.Max(a.Y, b.Y));
                            var distance = Math.Max(dx, dy);
                            if (distance >= nearest)
                                continue;
                            result = candidate;
                            nearest = distance;
                        }
                    }
                }
            }
        }

        public void SelectNode(string? id)
        {
            selectedId = id;
            InvalidateVisual();
        }

        public void SetViewport(Rect visible)
        {
            if (background.HasValue && cachedBounds.Contains(visible) && cachedBounds.Width <= 2 * visible.Width + 512)
                return;

            // Keep a buffer around the viewport. Panning inside it only moves the transform.
            cachedBounds = visible.Inflate(256);
            background = BuildGeometry(routes, cachedBounds, dense);
            InvalidateVisual();
        }

        private static (StreamGeometry Lines, StreamGeometry Arrows) BuildGeometry(
            IEnumerable<Route> routes, Rect clip, bool merge = false)
        {
            var lines = new StreamGeometry();
            var arrows = new StreamGeometry();
            var intervals = new Dictionary<(bool Vertical, double Axis), List<(double Start, double End)>>();
            using var stroke = lines.Open();
            using var fill = arrows.Open();
            foreach (var route in routes)
            {
                var points = route.Points;
                var drawing = false;
                for (var i = 1; i < points.Length; i++)
                {
                    var a = points[i - 1];
                    var b = points[i];
                    if (Math.Max(a.X, b.X) < clip.Left || Math.Min(a.X, b.X) > clip.Right ||
                        Math.Max(a.Y, b.Y) < clip.Top || Math.Min(a.Y, b.Y) > clip.Bottom)
                        continue;

                    if (merge)
                    {
                        var upright = a.X == b.X;
                        var key = (upright, upright ? a.X : a.Y);
                        if (!intervals.TryGetValue(key, out var runs))
                            intervals[key] = runs = [];
                        var first = upright ? a.Y : a.X;
                        var second = upright ? b.Y : b.X;
                        runs.Add((Math.Min(first, second), Math.Max(first, second)));
                        continue;
                    }
                    if (!drawing)
                        stroke.BeginFigure(Clamp(a), false);
                    stroke.LineTo(Clamp(b));
                    drawing = clip.Contains(b);
                    if (!drawing)
                        stroke.EndFigure(false);
                }
                if (drawing)
                    stroke.EndFigure(false);
                var tip = points[^1];
                if (!clip.Contains(tip))
                    continue;
                var tail = tip.X - Math.Sign(tip.X - points[^2].X) * 9;
                fill.BeginFigure(tip, true);
                fill.LineTo(new Point(tail, tip.Y - 4));
                fill.LineTo(new Point(tail, tip.Y + 4));
                fill.EndFigure(true);
            }
            // Dense graphs share long stretches of the same lane. Stroke each stretch once.
            foreach (var ((upright, axis), runs) in intervals)
            {
                runs.Sort();
                var (start, end) = runs[0];
                for (var i = 1; i < runs.Count; i++)
                {
                    if (runs[i].Start > end)
                    {
                        DrawRun(start, end);
                        start = runs[i].Start;
                    }
                    end = Math.Max(end, runs[i].End);
                }
                DrawRun(start, end);

                void DrawRun(double from, double to)
                {
                    stroke.BeginFigure(Clamp(upright ? new Point(axis, from) : new Point(from, axis)), false);
                    stroke.LineTo(Clamp(upright ? new Point(axis, to) : new Point(to, axis)));
                    stroke.EndFigure(false);
                }
            }
            return (lines, arrows);

            Point Clamp(Point point) => new(Math.Clamp(point.X, clip.Left, clip.Right),
                Math.Clamp(point.Y, clip.Top, clip.Bottom));
        }

        public override void Render(DrawingContext context)
        {
            if (background is { } geometry)
            {
                using var opacity = context.PushOpacity(selectedId is null ? 1 : 0.35);
                var brush = owner.GraphBrush("GraphEdge");
                context.DrawGeometry(null, new Pen(brush, 1.5), geometry.Lines);
                context.DrawGeometry(brush, null, geometry.Arrows);
            }

            if (selectedId is not null && incident.TryGetValue(selectedId, out var adjacent))
            {
                foreach (var group in adjacent.GroupBy(route => route.Edge.SourceId == selectedId))
                    DrawHighlight(group, owner.GraphBrush(group.Key ? "GraphOutgoing" : "GraphIncoming"));
            }


            void DrawHighlight(IEnumerable<Route> highlighted, IBrush brush)
            {
                var (lines, arrows) = BuildGeometry(highlighted, cachedBounds);
                context.DrawGeometry(null, new Pen(brush, 2.5), lines);
                context.DrawGeometry(brush, null, arrows);
            }
        }
    }
}
