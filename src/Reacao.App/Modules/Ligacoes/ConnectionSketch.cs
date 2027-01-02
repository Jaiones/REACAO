using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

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

    /// <summary>Classe de cada desenho, para agrupar a lista e a folha (pedido do João, 22/12).</summary>
    public static string ClassOf(string? kind) => kind switch
    {
        "DoubleSidedEndPlate" or "DoubleSidedClipAngles" or "MitredJoint" or "ApexHaunch" or "ThroughPlate" or "MomentBeamToBeam" or "WeldedShearPlate" => "beamBeam",
        "splice" or "ShearSplice" or "EndPlateSplice" => "splices",
        "columnBase" or "BaseWithTraverses" or "CornerBase" or "CutBase" or "TubeBase" or "AngleBase" => "bases",
        "Brace" or "Gusset" or "Crossing" or "Direct" => "bracing",
        "Cleat" or "Lap" or "Splice" => "purlins",
        "TubeSplice" or "BoxSplice" => "tubes",
        _ => "beamColumn",
    };

    /// <summary>Ordem das classes na lista e na folha.</summary>
    public static readonly string[] Groups = ["beamColumn", "beamBeam", "splices", "bases", "bracing", "purlins", "tubes"];

    // Aço em dois tons (mesa mais escura que a alma) para o perfil I se ler de longe; chapas azuis; solda laranja.
    private static readonly IBrush Steel = new ImmutableSolidColorBrush(Color.FromRgb(0xB4, 0xBC, 0xC6));
    private static readonly IBrush Flange = new ImmutableSolidColorBrush(Color.FromRgb(0x7C, 0x87, 0x94));
    private static readonly IBrush Plate = new ImmutableSolidColorBrush(Color.FromRgb(0x3E, 0x82, 0xD6));
    private static readonly IBrush Bolt = new ImmutableSolidColorBrush(Color.FromRgb(0x22, 0x26, 0x2B));
    private static readonly IBrush BoltHead = new ImmutableSolidColorBrush(Color.FromRgb(0xE6, 0xE9, 0xED));
    private static readonly IBrush Weld = new ImmutableSolidColorBrush(Color.FromRgb(0xF2, 0x9A, 0x1F));
    private static readonly IBrush Concrete = new ImmutableSolidColorBrush(Color.FromRgb(0xD3, 0xCD, 0xC1));
    private static readonly IPen Edge = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0x3A, 0x42, 0x4C)), 0.7);
    private static readonly IPen Hatch = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0xA8, 0xA0, 0x92)), 0.5);

    public override void Render(DrawingContext ctx)
    {
        // Desenho numa caixa de 56 × 44 escalada para o tamanho do controle.
        var s = Math.Min(Bounds.Width / 56, Bounds.Height / 44);
        using var _ = ctx.PushTransform(Matrix.CreateScale(s, s));
        void Box(IBrush b, double x, double y, double w, double h)
        {
            // Solda em faixa fina vira cordão: laranja com contorno escuro; o resto, caixa com aresta.
            ctx.DrawRectangle(b, Edge, new Rect(x, y, w, h));
        }

        void Dot(double x, double y) // parafuso: cabeça clara com o furo escuro, lê-se como parafuso e não como ponto
        {
            ctx.DrawEllipse(Bolt, null, new Point(x, y), 1.8, 1.8);
            ctx.DrawEllipse(BoltHead, null, new Point(x, y), 0.8, 0.8);
        }

        void Beam(double x, double w) // viga em elevação: alma clara, mesas escuras
        {
            ctx.DrawRectangle(Steel, Edge, new Rect(x, 15, w, 14));
            Box(Flange, x, 12, w, 3);
            Box(Flange, x, 29, w, 3);
        }

        void Column(double x) // pilar: mesa vista de lado (escura) e a alma atrás
        {
            Box(Steel, x + 4, 2, 10, 40);
            Box(Flange, x, 2, 4, 40);
            Box(Flange, x + 13, 2, 1.5, 40);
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
            case "WebContinuity":
                Column(4);
                Box(Plate, 4, 11, 14, 2.5);
                Box(Plate, 4, 30.5, 14, 2.5);
                Beam(19.5, 33);
                Box(Plate, 11, 17, 17, 10);
                Box(Weld, 18, 11, 1.5, 2.5);
                Box(Weld, 18, 30.5, 1.5, 2.5);
                Dot(25, 20);
                Dot(25, 25);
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
            // Modelos prontos gerados (chave do formato 32): vigas, emendas, bases, contraventamento e terças.
            case "ApexHaunch":
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(2, 22), new Point(27, 10), new Point(27, 22), new Point(2, 34)], true));
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(54, 22), new Point(29, 10), new Point(29, 22), new Point(54, 34)], true));
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(27, 22), new Point(27, 32), new Point(12, 29)], true));
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(29, 22), new Point(29, 32), new Point(44, 29)], true));
                Box(Plate, 26, 9, 1.5, 24);
                Box(Plate, 28.5, 9, 1.5, 24);
                foreach (var y in new[] { 13.0, 20.0, 29.0 })
                    Dot(28, y);
                break;
            case "MitredJoint":
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(2, 18), new Point(26, 18), new Point(30, 30), new Point(2, 30)], true));
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(27, 18), new Point(52, 4), new Point(54, 14), new Point(31, 30)], true));
                ctx.DrawLine(new Pen(Flange, 2), new Point(2, 18.5), new Point(26, 18.5));
                ctx.DrawLine(new Pen(Flange, 2), new Point(2, 29.5), new Point(30, 29.5));
                ctx.DrawLine(new Pen(Weld, 2), new Point(26.5, 18), new Point(30.5, 30));
                break;
            case "ThroughPlate":
            case "MomentBeamToBeam":
            case "WeldedShearPlate":
                // Viga principal cortada (perfil I em seção) e a secundária chegando pela direita.
                Box(Flange, 10, 6, 14, 3);
                Box(Flange, 10, 35, 14, 3);
                Box(Steel, 16, 9, 2, 26);
                Beam(26, 28);
                if (Kind == "WeldedShearPlate")
                {
                    Box(Plate, 18, 16, 15, 12);
                    Box(Weld, 18, 16, 1.2, 12);
                }
                else
                {
                    Box(Plate, 2, 16, 31, 12); // atravessa a alma
                    Dot(8, 20);
                    Dot(8, 25);
                }

                Dot(29.5, 20);
                Dot(29.5, 25);
                if (Kind == "MomentBeamToBeam")
                {
                    Box(Plate, 2, 9.5, 36, 2.5);
                    Box(Plate, 2, 32, 36, 2.5);
                    Dot(32, 10.7);
                    Dot(32, 33.2);
                }

                break;
            case "DoubleSidedEndPlate":
            case "DoubleSidedClipAngles":
                Box(Steel, 25, 2, 6, 40); // alma da viga de apoio, vista de topo
                Beam(2, 20);
                Beam(36, 18);
                var clip = Kind == "DoubleSidedClipAngles";
                Box(Plate, 22, clip ? 15 : 10, 3, clip ? 14 : 24);
                Box(Plate, 31, clip ? 15 : 10, 3, clip ? 14 : 24);
                foreach (var y in clip ? new[] { 18.5, 25.5 } : new[] { 13.0, 22.0, 31.0 })
                    Dot(28, y);
                break;
            case "ShearSplice":
            case "EndPlateSplice":
            case "Splice":
                Beam(2, 25);
                Beam(29, 25);
                if (Kind == "EndPlateSplice")
                {
                    Box(Plate, 25, 9, 2, 26);
                    Box(Plate, 27, 9, 2, 26);
                    foreach (var y in new[] { 11.0, 18.0, 26.0, 33.0 })
                        Dot(27, y);
                }
                else
                {
                    Box(Plate, 17, 16, 22, 12);
                    foreach (var x in new[] { 20.5, 24.0, 32.0, 35.5 })
                    {
                        Dot(x, 19.5);
                        Dot(x, 24.5);
                    }
                }

                break;
            case "BaseWithTraverses":
            case "CornerBase":
            case "CutBase":
            case "TubeBase":
            case "AngleBase":
                Box(Concrete, 6, 34, 44, 9);
                for (var hx = 8.0; hx < 50; hx += 4)
                    ctx.DrawLine(Hatch, new Point(hx, 43), new Point(hx + 3, 35));
                if (Kind == "CutBase")
                    ctx.DrawGeometry(Plate, Edge, new PolylineGeometry([new Point(16, 31), new Point(40, 31), new Point(44, 33.5), new Point(12, 33.5)], true));
                else
                    Box(Plate, Kind == "CornerBase" ? 18 : 12, 31, Kind == "CornerBase" ? 26 : 32, 3);
                if (Kind == "TubeBase")
                {
                    Box(Steel, 22, 2, 12, 29);
                    Box(Flange, 22, 2, 2, 29); // parede do tubo
                    Box(Flange, 32, 2, 2, 29);
                }
                else if (Kind == "AngleBase")
                {
                    Box(Steel, 24, 2, 3, 29); // aba de pé
                    Box(Flange, 27, 2, 8, 29); // a outra aba, vista de frente
                }
                else
                {
                    Box(Steel, 23, 2, 10, 29);
                    Box(Flange, 20, 2, 3, 29);
                    Box(Flange, 33, 2, 3, 29);
                }

                if (Kind == "BaseWithTraverses")
                {
                    Box(Plate, 12, 21, 8, 10);
                    Box(Plate, 36, 21, 8, 10);
                }

                foreach (var x in Kind == "CornerBase" ? new[] { 40.5 } : new[] { 15.5, 40.5 })
                {
                    ctx.DrawLine(new Pen(Bolt, 1.4), new Point(x, 28), new Point(x, 41));
                    ctx.DrawRectangle(Bolt, null, new Rect(x - 2, 28.5, 4, 1.6));
                }

                break;
            case "Brace":
            case "Gusset":
            case "Direct":
                Box(Steel, 2, 34, 52, 8); // viga ou pilar de apoio
                Box(Flange, 2, 34, 52, 2.5);
                Box(Flange, 2, 40, 52, 2);
                if (Kind != "Direct")
                    ctx.DrawGeometry(Plate, Edge, new PolylineGeometry([new Point(14, 34), new Point(42, 34), new Point(38, 20), new Point(24, 16)], true));
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(30, 30), new Point(34, 26), new Point(52, 4), new Point(48, 2)], true));
                if (Kind == "Gusset")
                    ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(26, 30), new Point(22, 26), new Point(4, 4), new Point(8, 2)], true));
                Dot(34, 28);
                Dot(38.5, 22.5);
                if (Kind == "Gusset")
                {
                    Dot(22, 28);
                    Dot(17.5, 22.5);
                }

                break;
            case "Crossing":
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(2, 4), new Point(6, 2), new Point(54, 40), new Point(50, 42)], true));
                ctx.DrawGeometry(Steel, Edge, new PolylineGeometry([new Point(50, 2), new Point(54, 4), new Point(6, 42), new Point(2, 40)], true));
                Box(Plate, 20, 14, 16, 16);
                foreach (var (x, y) in new[] { (23.0, 17.0), (33.0, 17.0), (23.0, 27.0), (33.0, 27.0) })
                    Dot(x, y);
                break;
            case "TubeSplice":
            case "BoxSplice":
                Box(Steel, 2, 14, 24, 16);
                Box(Steel, 30, 14, 24, 16);
                foreach (var x in new[] { 2.0, 30.0 })
                {
                    Box(Flange, x, 14, 24, 2); // paredes do tubo
                    Box(Flange, x, 28, 24, 2);
                }

                Box(Plate, 25, 4, 3, 36);
                Box(Plate, 28, 4, 3, 36);
                Box(Weld, 23.8, 14, 1.2, 16);
                Box(Weld, 31, 14, 1.2, 16);
                Dot(28, 8);
                Dot(28, 36);
                break;
            case "Cleat":
            case "Lap":
                Box(Steel, 2, 34, 52, 8); // tesoura ou viga de apoio
                Box(Flange, 2, 34, 52, 2.5);
                Box(Flange, 2, 40, 52, 2);
                Box(Plate, 24, 18, 8, 16);
                Box(Steel, Kind == "Lap" ? 4 : 2, 20, Kind == "Lap" ? 34 : 23, 10);
                Box(Steel, Kind == "Lap" ? 18 : 31, 20, Kind == "Lap" ? 34 : 23, 10);
                Box(Flange, 2, 20, 52, 1.5); // mesas da terça (perfil U enrijecido)
                Box(Flange, 2, 28.5, 52, 1.5);
                Dot(28, 25);
                if (Kind == "Lap")
                {
                    Dot(20, 25);
                    Dot(36, 25);
                }

                break;
            case "columnBase":
                Box(Concrete, 6, 34, 44, 9);
                for (var hx = 8.0; hx < 50; hx += 4)
                    ctx.DrawLine(Hatch, new Point(hx, 43), new Point(hx + 3, 35));
                Box(Plate, 12, 31, 32, 3);
                Box(Steel, 23, 2, 10, 29);
                Box(Flange, 20, 2, 3, 29);
                Box(Flange, 33, 2, 3, 29);
                foreach (var x in new[] { 15.5, 40.5 })
                {
                    ctx.DrawLine(new Pen(Bolt, 1.4), new Point(x, 28), new Point(x, 41));
                    ctx.DrawRectangle(Bolt, null, new Rect(x - 2, 28.5, 4, 1.6));
                }

                break;
        }
    }
}
