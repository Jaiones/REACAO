using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Rigidez inicial à rotação S_j,ini da ligação no eixo forte da viga (roteiro 8.3, para a mola do Motor), pelo método
/// dos componentes da EN 1993-1-8:2005, 6.3 (a NBR 8800 não traz o cálculo). S_j,ini = E·z²/Σ(1/k_i) (6.27, μ = 1).
/// <para>
/// Só a chapa de extremidade na altura da viga (rente) na mesa do pilar, com a linha de parafusos de cima como a única
/// tracionada. Componentes da Tabela 6.11: alma do pilar ao cisalhamento (k₁, β = 1 da Tabela 5.4), à compressão
/// (k₂) e à tração (k₃), mesa do pilar à flexão (k₄), chapa à flexão (k₅) e parafusos à tração (k₁₀).
/// </para>
/// </summary>
public static class ConnectionStiffness
{
    /// <summary>Mensagem das ligações que o Motor trata como rótula.</summary>
    public const string Flexible = "ligação flexível: tratar como rótula";

    /// <summary>
    /// S_j,ini (kN·m/rad, com E do modelo em kN/m² e medidas em m), ou o motivo de não calcular. Cantoneiras de alma,
    /// chapa de cisalhamento, chapa de extremidade mais baixa que a viga e a da altura dela em ponta rotulada, se a chapa é
    /// dúctil, devolvem <see cref="Flexible"/>.
    /// </summary>
    public static (double? Initial, string? Problem) Initial(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c is DoubleAngleConnection or ShearPlateConnection)
        {
            return (null, Flexible);
        }

        // Chapa estendida, joelho e cumeeira: pelo método dos componentes de várias linhas, com a mesa de cima tracionada.
        // shortcut: a mola tem um valor só; o lado de cima tracionado é o do momento negativo nos apoios, que governa nas
        // cargas de gravidade. Trocar quando o Motor aceitar mola diferente por sentido.
        if (c is GenericConnection generic && generic.Template is { } t && EndPlateMomentDesign.Templates.Contains(t))
        {
            try
            {
                return (EndPlateMomentDesign.Resistance(EndPlateMomentDesign.From(model, generic, topTension: true)).Stiffness, null);
            }
            catch (ArgumentException e)
            {
                return (null, $"Ligação {c.Id}: {e.Message}");
            }
        }

        if (c is not EndPlateConnection p)
        {
            return (null, $"Ligação {c.Id}: rigidez de {c.GetType().Name} ainda não calculada.");
        }

        var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        var column = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        if (beam is null || column is null)
        {
            return (null, $"Ligação {c.Id}: barra {(beam is null ? c.SupportedMember : c.SupportingMember)} fora do modelo.");
        }

        double? B(string n) => ConnectionChecks.Dimension(beam, n);
        double? C(string n) => ConnectionChecks.Dimension(column, n);
        if (B("d") is not { } db || B("tf") is not { } tfb || B("tw") is not { } twb
            || C("d") is not { } hc || C("bf") is not { } bfc || C("tf") is not { } tfc || C("tw") is not { } twc)
        {
            return (null, $"Ligação {c.Id}: viga e pilar precisam de perfil I de catálogo.");
        }

        if (p.Plate.Height < db - 1e-9)
        {
            return (null, Flexible);
        }

        // Ponta rotulada pelo usuário com chapa que escoa antes dos parafusos (EN 1993-1-8:2005, 6.4.2(2)): gira sem perder a
        // cortante, como a chapa de extremidade da altura da viga que o SCI P358 trata como ligação simples. A mola aí punha
        // na ponta um momento que a verificação da articulada não aceita.
        if (Released(beam, c.Node)
            && p.Plate.Thickness <= 0.36 * p.Bolts.Diameter * Math.Sqrt(ConnectionMaterials.Bolt(p.Bolts.Grade).Fub / ConnectionMaterials.Steel(p.Plate.Steel).Fy))
        {
            return (null, Flexible);
        }

        if (c.Face != SupportFace.ColumnFlange)
        {
            return (null, $"Ligação {c.Id}: rigidez só na mesa do pilar (alma do pilar e viga-viga ainda não).");
        }

        var g = p.Bolts;
        if (g.Columns != 2)
        {
            return (null, $"Ligação {c.Id}: rigidez só com duas colunas de parafusos.");
        }

        // shortcut: o modelo não diz onde o grupo fica na chapa; supõe o grupo centrado na altura. Trocar quando a
        // posição entrar no formato.
        var top = (p.Plate.Height - (g.Rows - 1) * g.Pitch) / 2;
        if (top <= tfb)
        {
            return (null, $"Ligação {c.Id}: a linha de cima precisa ficar abaixo da mesa tracionada.");
        }

        var rc = C("r") ?? 0;
        var z = db - top - tfb / 2;
        var area = 2 * bfc * tfc + (hc - 2 * tfc) * twc + (4 - Math.PI) * rc * rc;
        var avc = area - 2 * bfc * tfc + (twc + 2 * rc) * tfc;
        var dc = hc - 2 * (tfc + rc);

        // Linha tracionada como T equivalente (Tabela 6.4 para a mesa do pilar, linha interna para a chapa).
        var w = g.Gauge;
        var mc = (w - twc) / 2 - 0.8 * rc;
        var ec = (bfc - w) / 2;
        var leffc = Math.Min(2 * Math.PI * mc, 4 * mc + 1.25 * ec);
        var mp = (w - twb) / 2 - 0.8 * p.WebWeld.Leg; // 0,8·a·√2 com a garganta a = d_w·√2/2
        var ep = (p.Plate.Width - w) / 2;
        // shortcut: na chapa usa o padrão da linha interna; a linha junto à mesa (α da Figura 6.11) dá rigidez maior.
        var leffp = Math.Min(2 * Math.PI * mp, 4 * mp + 1.25 * ep);
        if (!(mc > 0) || !(mp > 0) || !(z > 0))
        {
            return (null, $"Ligação {c.Id}: gabarito dos parafusos não cabe entre a alma e as bordas.");
        }

        // Compressão: largura efetiva com a mesa da viga, a solda e o espalhamento rente pela chapa (s_p = t_p).
        var beffc = tfb + 2 * p.FlangeWeld.Leg + 5 * (tfc + rc) + p.Plate.Thickness; // 2·√2·a = 2·d_w
        var ab = Math.PI * g.Diameter * g.Diameter / 4;
        // shortcut: L_b com duas arruelas de 4 mm e meia altura de cabeça mais porca ≈ 0,75·d; A_s = 0,75·A_b (6.3.3.1 da NBR 8800).
        var lb = p.Plate.Thickness + tfc + 0.008 + 0.75 * g.Diameter;

        var k = new[]
        {
            0.38 * avc / z,
            0.7 * beffc * twc / dc,
            0.7 * leffc * twc / dc,
            0.9 * leffc * Math.Pow(tfc, 3) / Math.Pow(mc, 3),
            0.9 * leffp * Math.Pow(p.Plate.Thickness, 3) / Math.Pow(mp, 3),
            1.6 * 0.75 * ab / lb,
        };
        return (column.Material.ElasticModulus * z * z / k.Sum(x => 1 / x), null);
    }

    /// <summary>A ponta da viga no nó está rotulada no eixo forte.</summary>
    private static bool Released(Member beam, int node)
    {
        var end = beam.Start.Id == node ? beam.ConnectionAtStart : beam.ConnectionAtEnd;
        return (beam.Section.AxisOnLocalY == SectionAxis.Y ? end.Mz : end.My) == 0;
    }
}
