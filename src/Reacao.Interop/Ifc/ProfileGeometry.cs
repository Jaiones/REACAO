using GeometryGym.Ifc;

namespace Reacao.Interop.Ifc;

/// <summary>
/// Propriedades da seção pela forma paramétrica do perfil IFC, nas unidades do arquivo, para quando o arquivo não traz o
/// Pset_ProfileMechanical (SAP2000, ETABS e Karamba gravam só a forma). Os nomes são os do Pset. Eixo y do Pset = eixo
/// x do perfil (horizontal): o I em pé tem a inércia maior em y, como no exemplo da buildingSMART. Cantos e
/// concordâncias ficam de fora.
/// </summary>
internal static class ProfileGeometry
{
    public static string Label(string name) => name switch
    {
        "CrossSectionArea" => "área",
        "MomentOfInertiaY" => "Iy",
        "MomentOfInertiaZ" => "Iz",
        "TorsionalConstantX" => "J",
        _ => name,
    };

    public static IReadOnlyList<(string Name, double Value)> Of(IfcProfileDef profile)
    {
        switch (profile)
        {
            case IfcRectangleHollowProfileDef r when r.WallThickness > 0:
                return Hollow(r.XDim, r.YDim, r.WallThickness);
            case IfcRectangleProfileDef r:
                return Rectangle(r.XDim, r.YDim);
            case IfcCircleHollowProfileDef c when c.WallThickness > 0:
                return Tube(c.Radius, c.WallThickness);
            case IfcCircleProfileDef c:
                return Tube(c.Radius, c.Radius);
            case IfcIShapeProfileDef i:
                return IShape(i.OverallWidth, i.OverallDepth, i.WebThickness, i.FlangeThickness);
            default:
                return [];
        }
    }

    private static (string, double)[] Values(double a, double iy, double iz, double j) =>
        [("CrossSectionArea", a), ("MomentOfInertiaY", iy), ("MomentOfInertiaZ", iz), ("TorsionalConstantX", j)];

    /// <summary>Retângulo b (x) por h (y). J de Saint-Venant pela aproximação de Roark (7ª ed., tab. 10.7, caso 4).</summary>
    internal static (string, double)[] Rectangle(double b, double h)
    {
        var (lo, hi) = (Math.Min(b, h), Math.Max(b, h));
        var j = hi * Math.Pow(lo, 3) * (1.0 / 3 - 0.21 * lo / hi * (1 - Math.Pow(lo / hi, 4) / 12));
        return Values(b * h, b * h * h * h / 12, h * b * b * b / 12, j);
    }

    /// <summary>Tubo circular de raio externo r e parede t (t = r: seção cheia).</summary>
    internal static (string, double)[] Tube(double r, double t)
    {
        var ri = Math.Max(r - t, 0);
        var i = Math.PI * (Math.Pow(r, 4) - Math.Pow(ri, 4)) / 4;
        return Values(Math.PI * (r * r - ri * ri), i, i, 2 * i);
    }

    /// <summary>Tubo retangular b por h com parede t; J de parede fina pela fórmula de Bredt na linha média.</summary>
    internal static (string, double)[] Hollow(double b, double h, double t)
    {
        var (bi, hi) = (b - 2 * t, h - 2 * t);
        var (bm, hm) = (b - t, h - t);
        return Values(b * h - bi * hi, (b * h * h * h - bi * hi * hi * hi) / 12, (h * b * b * b - hi * bi * bi * bi) / 12,
            2 * t * bm * bm * hm * hm / (bm + hm));
    }

    /// <summary>I duplamente simétrico de mesas b × tf e alma tw, altura total h; J pela soma dos retângulos (b·t³/3).</summary>
    internal static (string, double)[] IShape(double b, double h, double tw, double tf)
    {
        var hw = h - 2 * tf;
        return Values(2 * b * tf + hw * tw, (b * h * h * h - (b - tw) * hw * hw * hw) / 12, (2 * tf * b * b * b + hw * tw * tw * tw) / 12,
            (2 * b * tf * tf * tf + hw * tw * tw * tw) / 3);
    }
}
