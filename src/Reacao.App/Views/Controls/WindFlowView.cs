using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.Core.Model;
using Reacao.Editor.Scene;
using Reacao.OpenFoam;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Janela do vento no túnel virtual: setas da velocidade num plano do OpenFOAM, coloridas pela velocidade (escala de
/// <see cref="ColorScale"/>), e o Cp nas faces da edificação em pontos (vermelho pressão, azul sucção). Em planta usa o
/// plano horizontal a meia altura (x, y); em corte, o vertical na linha do vento (distância ao longo do vento, z).
/// </summary>
public sealed class WindFlowView : Control
{
    private const int MaxArrows = 1500;

    public static readonly StyledProperty<FlowField?> FieldProperty = AvaloniaProperty.Register<WindFlowView, FlowField?>(nameof(Field));

    public static readonly StyledProperty<bool> SectionProperty = AvaloniaProperty.Register<WindFlowView, bool>(nameof(Section));

    public static readonly StyledProperty<bool> StreamlinesProperty = AvaloniaProperty.Register<WindFlowView, bool>(nameof(Streamlines));

    /// <summary>Desenha as linhas de corrente do corte (<see cref="Controls.Streamlines"/>) por baixo das setas.</summary>
    public bool Streamlines
    {
        get => GetValue(StreamlinesProperty);
        set => SetValue(StreamlinesProperty, value);
    }

    static WindFlowView() => AffectsRender<WindFlowView>(FieldProperty, SectionProperty, StreamlinesProperty);

    public FlowField? Field
    {
        get => GetValue(FieldProperty);
        set => SetValue(FieldProperty, value);
    }

    /// <summary>Verdadeiro mostra o corte vertical; falso, a planta.</summary>
    public bool Section
    {
        get => GetValue(SectionProperty);
        set => SetValue(SectionProperty, value);
    }

    /// <summary>Maior velocidade do plano mostrado (m/s), para a legenda.</summary>
    public static double MaxSpeed(FlowPlane plane) => plane.Velocities.Count == 0 ? 0 : plane.Velocities.Max(v => v.Length);

    public override void Render(DrawingContext c)
    {
        if (Field is not { } f || Bounds.Width < 40 || Bounds.Height < 40)
            return;
        var rad = f.Direction * Math.PI / 180;
        var along = new Vector3(Math.Cos(rad), Math.Sin(rad), 0);
        (double X, double Y) P(Vector3 p) => Section ? (Vector3.Dot(p, along), p.Z) : (p.X, p.Y);
        var plane = Section ? f.Vertical : f.Horizontal;
        var pts = plane.Points.Select(P).Concat(f.Building.Points.Select(P)).ToList();
        if (pts.Count == 0)
            return;
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        var scale = Math.Min((Bounds.Width - 20) / Math.Max(maxX - minX, 1e-6), (Bounds.Height - 20) / Math.Max(maxY - minY, 1e-6));
        var x0 = (Bounds.Width - (maxX - minX) * scale) / 2;
        var y0 = (Bounds.Height - (maxY - minY) * scale) / 2;
        Point S(double x, double y) => new(x0 + (x - minX) * scale, Bounds.Height - y0 - (y - minY) * scale);

        var vmax = Math.Max(MaxSpeed(plane), 1e-9);
        if (Streamlines)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(150, 0x9A, 0xA4, 0xB2)), 1);
            var vel = plane.Velocities.Select(v => Section ? (Vector3.Dot(v, along), v.Z) : (v.X, v.Y)).ToList();
            foreach (var line in Controls.Streamlines.Trace(plane.Points.Select(P).ToList(), vel))
                for (var i = 0; i + 1 < line.Count; i++)
                    c.DrawLine(pen, S(line[i].X, line[i].Y), S(line[i + 1].X, line[i + 1].Y));
        }

        var n = plane.Points.Count;
        var step = Math.Max(1, n / MaxArrows);
        // Seta mais longa ≈ espaçamento médio entre as setas desenhadas.
        var spacing = Math.Sqrt((maxX - minX) * (maxY - minY) / Math.Max(1, n / step)) * scale;
        for (var i = 0; i < n; i += step)
        {
            var (x, y) = P(plane.Points[i]);
            var v = plane.Velocities[i];
            var (vx, vy) = Section ? (Vector3.Dot(v, along), v.Z) : (v.X, v.Y);
            var len = Math.Sqrt(vx * vx + vy * vy);
            if (len < 1e-9)
                continue;
            var a = S(x, y);
            var k = 0.9 * spacing * (v.Length / vmax) / len;
            var b = new Point(a.X + vx * k, a.Y - vy * k);
            var pen = new Pen(new SolidColorBrush(Color.FromUInt32(ColorScale.Of(v.Length / vmax))), 1.1);
            c.DrawLine(pen, a, b);
            var dx = (b.X - a.X) / Math.Max(1e-9, Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)));
            var dy = (b.Y - a.Y) / Math.Max(1e-9, Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)));
            c.DrawLine(pen, b, new Point(b.X - 3 * dx + 2 * dy, b.Y - 3 * dy - 2 * dx));
            c.DrawLine(pen, b, new Point(b.X - 3 * dx - 2 * dy, b.Y - 3 * dy + 2 * dx));
        }

        var cpMax = Math.Max(f.Building.Cp.Count == 0 ? 1 : f.Building.Cp.Max(Math.Abs), 1e-9);
        for (var i = 0; i < f.Building.Points.Count; i++)
        {
            var (x, y) = P(f.Building.Points[i]);
            var cp = f.Building.Cp[i];
            var t = (byte)Math.Round(80 + 175 * Math.Min(1, Math.Abs(cp) / cpMax));
            var color = cp >= 0 ? Color.FromArgb(t, 0xE5, 0x38, 0x3B) : Color.FromArgb(t, 0x2B, 0x4B, 0xD8);
            c.DrawEllipse(new SolidColorBrush(color), null, S(x, y), 3, 3);
        }
    }
}
