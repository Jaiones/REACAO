using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Linha de corrente na terça ou longarina (m, kN): a barra redonda rosqueada passa por um furo na alma e fecha com porca
/// e arruela lisa de cada lado. Cada barra que chega ao nó é verificada à tração na rosca (ABNT NBR 8800:2024, 6.3.3.1,
/// com o limite A_b·f_y/γ_a1 da barra rosqueada) e a alma, ao rasgamento sob a arruela pela maior tração (ABNT NBR
/// 14762:2010, 10.5.3.2, por analogia com o parafuso com arruela: 1,5·t·d_w·f_u/γ, γ = 2,00). A alma da terça
/// formada a frio é fina; na laminada a mesma expressão fica a favor da segurança.
/// </summary>
public static class SagRodDesign
{
    /// <summary>Diâmetro externo da arruela lisa, 2·d (próximo da ISO 7089 nos diâmetros de corrente, 10 a 16 mm).</summary>
    public static double Washer(double diameter) => 2 * diameter;

    /// <summary>
    /// Espessura mínima da alma (m) para a tração <paramref name="force"/> (kN) da corrente de diâmetro
    /// <paramref name="diameter"/> (m) não rasgar a alma sob a arruela, aço de f_u <paramref name="fu"/> (kN/m²): a conta
    /// de <see cref="Check"/> ao contrário. A troca pelo mais leve usa como piso da espessura da terça.
    /// </summary>
    public static double MinimumWeb(double diameter, double force, double fu) => force * 2.00 / (1.5 * Washer(diameter) * fu);

    /// <summary>Diâmetro da barra redonda de catálogo; nulo para outras seções.</summary>
    public static double? Diameter(Member m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return m.Section.Profile is { } reference
            && ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == reference.Catalog) is { } catalog
            && catalog.TryFind(reference.Designation, out var p) && p.Shape == ProfileShape.RoundBar && p.Dimensions.TryGetValue("d", out var d)
            ? d / 1000
            : null;
    }

    /// <summary>
    /// Verifica a corrente no nó: barras de diâmetro <paramref name="diameter"/> e aço <paramref name="rodSteel"/>, alma
    /// da terça de espessura <paramref name="web"/> e aço <paramref name="webSteel"/>, e a maior tração de cada barra (kN).
    /// Com <paramref name="beam"/>, é o X de barra redonda da cobertura atravessando a alma da viga I: a mesma conta, com
    /// a tração inteira contra a alma (a arruela biselada leva a barra inclinada), a favor da segurança.
    /// </summary>
    public static CalcStep Check(double diameter, ConnectionSteel rodSteel, double web, ConnectionSteel webSteel, IReadOnlyList<double> tensions, int id = 0, bool beam = false)
    {
        ArgumentNullException.ThrowIfNull(tensions);
        if (!(diameter > 0) || !(web > 0) || tensions.Count == 0)
        {
            throw new ArgumentException("A corrente precisa de diâmetro, espessura da alma e ao menos uma barra.");
        }

        var root = new CalcStep { Id = "ligacao.corrente", Title = beam ? $"Ligação {id}: barras redondas na alma da viga" : $"Ligação {id}: linha de corrente na alma da terça" };
        var rod = BoltMaterial.Rod(ConnectionMaterials.Steel(rodSteel));
        for (var i = 0; i < tensions.Count; i++)
        {
            root.Add(Nbr8800Connections.BoltTension(diameter, rod, force: tensions[i]).Trail.Titled(tensions.Count == 1 ? "Tração na barra" : $"Tração na barra {i + 1}"));
        }

        var fu = ConnectionMaterials.Steel(webSteel).Fu;
        var dw = Washer(diameter);
        var rd = 1.5 * web * dw * fu / 2.00;
        var force = tensions.Max();
        root.Add(new CalcStep
        {
            Id = "ligacao.corrente.rasgamento",
            Title = "Rasgamento da alma sob a arruela",
            Formula = "F_r,Rd = 1,5·t·d_w·f_u/γ, γ = 2,00",
            Symbols = new[]
            {
                new TrailSymbol("t", web, "m", beam ? "alma da viga" : "alma da terça"), new TrailSymbol("d_w", dw, "m", "arruela lisa, 2·d"),
                new TrailSymbol("f_u", fu, "kN/m²", webSteel.Name), new TrailSymbol("F_t,Sd", force, "kN", "maior tração das barras"),
            },
            Value = rd,
            Unit = "kN",
            Norm = Nbr14762.Ref("10.5.3.2"),
            Comment = "Por analogia com o parafuso com arruela; a porca do outro lado alivia a diferença, aqui desprezada.",
            Verdict = new TrailVerdict(force <= rd, force / rd),
        });
        return Parts.Close(root);
    }
}
