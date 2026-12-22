using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>
/// Desenho esquemático (vista lateral) de cada ligação clássica, para escolher pelo desenho e não só pelo nome
/// (pedido do João, 21/12): pilar ou viga em cinza, chapas em azul, parafusos em pontos e soldas em amarelo.
/// </summary>
public sealed class ConnectionSketch : Control
{
    public static readonly StyledProperty<string?> KindProperty = AvaloniaProperty.Register<ConnectionSketch, string?>(nameof(Kind));

    static ConnectionSketch() => AffectsRender<ConnectionSketch>(KindProperty);

    public ConnectionSketch()
    {
        Width = 56;
        Height = 44;
    }

    /// <summary>shearPlate, doubleAngle, endPlate, splice ou columnBase.</summary>
    public string? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private static readonly IBrush Steel = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB0));
    private static readonly IBrush Plate = new SolidColorBrush(Color.FromRgb(0x4F, 0x8F, 0xD8));
    private static readonly IBrush Bolt = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30));
    private static readonly IBrush Weld = new SolidColorBrush(Color.FromRgb(0xE8, 0xC4, 0x3A));
    private static readonly IBrush Concrete = new SolidColorBrush(Color.FromRgb(0xC8, 0xC2, 0xB6));
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.FromRgb(0x50, 0x58, 0x62)), 0.8);

    public override void Render(DrawingContext ctx)
    {
        // Desenho numa caixa de 56 × 44 escalada para o tamanho do controle.
        var s = Math.Min(Bounds.Width / 56, Bounds.Height / 44);
        using var _ = ctx.PushTransform(Matrix.CreateScale(s, s));
        void Box(IBrush b, double x, double y, double w, double h) => ctx.DrawRectangle(b, Edge, new Rect(x, y, w, h));
        void Dot(double x, double y) => ctx.DrawEllipse(Bolt, null, new Point(x, y), 1.6, 1.6);
        void Beam(double x, double w) // viga em elevação: mesas e alma
        {
            Box(Steel, x, 12, w, 3);
            Box(Steel, x, 29, w, 3);
            ctx.DrawRectangle(Steel, null, new Rect(x, 15, w, 14));
        }

        void Column(double x) // pilar visto pela mesa
        {
            Box(Steel, x, 2, 4, 40);
            Box(Steel, x + 4, 2, 10, 40);
        }

        switch (Kind)
        {
            case "shearPlate":
                Column(4);
                Beam(24, 30);
                Box(Weld, 18, 16, 1.5, 12);
                Box(Plate, 19.5, 16, 14, 12); // a chapa por cima da alma da viga
                Dot(29.5, 19);
                Dot(29.5, 25);
                break;
            case "doubleAngle":
                Column(4);
                Beam(23, 31);
                Box(Plate, 18, 15, 2.5, 14);
                Box(Plate, 20.5, 15, 11, 14);
                Dot(19.2, 18.5);
                Dot(19.2, 25.5);
                Dot(27, 18.5);
                Dot(27, 25.5);
                break;
            case "endPlate":
                Column(4);
                Box(Plate, 18, 9, 3, 26);
                Box(Weld, 21, 12, 1.5, 20);
                Beam(22.5, 31.5);
                Dot(19.5, 11);
                Dot(19.5, 18);
                Dot(19.5, 26);
                Dot(19.5, 33);
                break;
            case "splice":
                Beam(2, 25);
                Beam(29, 25);
                Box(Plate, 17, 17, 22, 10);
                Box(Plate, 17, 9, 22, 3);
                Box(Plate, 17, 32, 22, 3);
                foreach (var x in new[] { 21.0, 24.5, 31.5, 35.0 })
                    Dot(x, 22);
                break;
            // Modelos prontos clássicos (ClassicTemplates): mesmo leiaute, pilar à esquerda e viga à direita.
            case "ExtendedEndPlate":
                Column(4);
                Box(Plate, 18, 4, 3, 36);
                Box(Weld, 21, 12, 1.5, 20);
                Beam(22.5, 31.5);
                foreach (var y in new[] { 7.0, 17.0, 27.0, 37.0 })
                    Dot(19.5, y);
                break;
            case "HaunchedKnee":
                Column(4);
                Box(Plate, 18, 6, 3, 36);
                Beam(21, 33);
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(21, 32), new Point(21, 41), new Point(44, 32)], true)); // mísula
                foreach (var y in new[] { 9.0, 17.0, 27.0, 38.0 })
                    Dot(19.5, y);
                break;
            case "WeldedBeam":
                Column(4);
                Beam(19.5, 34.5);
                Box(Weld, 18, 12, 1.5, 20);
                break;
            case "MomentFlangePlates":
                Column(4);
                Beam(20, 34);
                Box(Plate, 19.5, 9, 16, 3);
                Box(Plate, 19.5, 32, 16, 3);
                Box(Plate, 19.5, 17, 9, 10);
                Box(Weld, 18, 9, 1.5, 26);
                foreach (var x in new[] { 26.0, 32.0 })
                {
                    Dot(x, 10.5);
                    Dot(x, 33.5);
                }

                Dot(25, 22);
                break;
            case "MomentFlangeTees":
                Column(4);
                Beam(21, 33);
                Box(Plate, 18, 2, 2.5, 10);
                Box(Plate, 20.5, 9, 13, 3);
                Box(Plate, 18, 32, 2.5, 10);
                Box(Plate, 20.5, 32, 13, 3);
                foreach (var x in new[] { 26.0, 31.0 })
                {
                    Dot(x, 10.5);
                    Dot(x, 33.5);
                }

                Dot(19.2, 5);
                Dot(19.2, 39);
                break;
            case "SeatedAngle":
                Column(4);
                Beam(21, 33);
                Box(Plate, 18, 32, 2.5, 10);
                Box(Plate, 20.5, 32, 10, 2.5);
                Box(Plate, 18, 2, 2.5, 10);
                Box(Plate, 20.5, 9.5, 10, 2.5);
                Dot(19.2, 38);
                Dot(19.2, 6);
                Dot(26, 33.2);
                Dot(26, 10.7);
                break;
            case "StiffenedSeat":
                Column(4);
                Beam(21, 33);
                Box(Plate, 18, 32, 14, 2.5);
                ctx.DrawGeometry(Plate, Edge, new PolylineGeometry([new Point(18, 34.5), new Point(31, 34.5), new Point(18, 43)], true));
                Box(Weld, 18, 32, 1.2, 11);
                Dot(27, 33.2);
                break;
            case "SeatTee":
                Column(4);
                Beam(22, 32);
                Box(Plate, 18, 28, 2.5, 14);
                Box(Plate, 20.5, 32, 12, 3);
                Dot(19.2, 30);
                Dot(19.2, 40);
                Dot(27, 33.5);
                break;
            case "Tee":
                Column(4);
                Beam(21, 33);
                Box(Plate, 18, 14, 2.5, 16);
                Box(Plate, 20.5, 18, 12, 8);
                Dot(19.2, 17);
                Dot(19.2, 27);
                Dot(28, 22);
                break;
            case "columnBase":
                Box(Concrete, 6, 34, 44, 9);
                Box(Plate, 12, 31, 32, 3);
                Box(Steel, 20, 2, 3, 29);
                Box(Steel, 23, 2, 10, 29);
                Box(Steel, 33, 2, 3, 29);
                foreach (var x in new[] { 15.5, 40.5 })
                {
                    ctx.DrawLine(new Pen(Bolt, 1.4), new Point(x, 28), new Point(x, 41));
                    ctx.DrawRectangle(Bolt, null, new Rect(x - 2, 28.5, 4, 1.6));
                }

                break;
        }
    }
}
