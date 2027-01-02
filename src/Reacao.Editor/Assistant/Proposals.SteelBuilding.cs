using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

/// <summary>Laje mista de steel deck do prédio de aço: altura da fôrma e espessura da capa (m), f_ck (MPa) e os pinos.</summary>
public sealed record SteelDeckData(double AlturaForma, double EspessuraCapa, double Fck, double DiametroPino = 0.019, double FuPino = 415,
    double EspacamentoPinos = 0.3);

/// <summary>
/// Gerador de prédio de aço de andares (roteiro 5.2d), o mesmo da tela (<see cref="GeneratorEdits.SteelBuilding"/>):
/// pilares contínuos, vigas principais em X divididas pelas secundárias, vigas em Y, vigas rotuladas, X de
/// contraventamento, diafragma e um pano de carga por vão em cada piso. Com <see cref="Laje"/>, as vigas recebem o critério
/// de viga mista e cada vão ganha a laje de steel deck no lugar do pano de piso. Só geometria, seções, apoios e critérios.
/// </summary>
public sealed record SteelBuildingOp(IReadOnlyList<double> VaosX, IReadOnlyList<double> VaosY, IReadOnlyList<double> Alturas, string SecaoPilar,
    string SecaoViga, string SecaoSecundaria, string SecaoContraventamento, string Material, string Apoio = "rotula", int Secundarias = 2,
    IReadOnlyList<int>? VaosContraventadosX = null, IReadOnlyList<int>? VaosContraventadosY = null, SteelDeckData? Laje = null,
    double X = 0, double Y = 0, double Z = 0) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        Finite("Origem do prédio", X, Y, Z);
        var after = Checked(() => ToEdit(d).Apply(d));
        var changes = after.Members.Values.Where(m => !d.Members.ContainsKey(m.Id))
            .GroupBy(m => m.Criterion?.Name ?? "—")
            .Select(g => new ProposalChange($"{g.Key}: {g.Count()} barras novas", "—", $"{g.First().Section.Name}, {Label(g.First().Material)}"))
            .ToList();
        changes.Add(new ProposalChange("pisos", "—", $"{after.Diaphragms.Count - d.Diaphragms.Count} diafragmas rígidos, " + (after.Plates.Count > d.Plates.Count
            ? $"{after.Plates.Count - d.Plates.Count} lajes de steel deck (nervuras ao longo de X, faixas apoiadas nas secundárias; o peso entra no peso próprio, a carga de uso vai por carga_laje)"
            : $"{after.LoadPanels.Count - d.LoadPanels.Count - 2 * Alturas.Count * (VaosX.Count + VaosY.Count)} panos de carga numa direção (ao longo de X, apoiados nas secundárias)")));
        if (Laje is { } l)
            changes.Add(new ProposalChange("vigas", "—", $"viga mista: fôrma {F(l.AlturaForma)} m, capa {F(l.EspessuraCapa)} m, f_ck {F(l.Fck)} MPa, " +
                $"pinos ø{F(l.DiametroPino * 1000)} mm a cada {F(l.EspacamentoPinos)} m, não escorada"));
        changes.Add(new ProposalChange("bases, apoio", "—", SetSupportOp.Name(SetSupportOp.Type(Apoio))));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => Checked(() => GeneratorEdits.SteelBuilding(new Vec3(X, Y, Z), VaosX, VaosY, Alturas,
        ResolveSection(d, SecaoPilar), ResolveSection(d, SecaoViga), ResolveSection(d, SecaoSecundaria), ResolveSection(d, SecaoContraventamento),
        ResolveMaterial(d, Material), SetSupportOp.Type(Apoio), Secundarias, VaosContraventadosX, VaosContraventadosY,
        Laje is { } l ? new DeckSlab(l.AlturaForma, l.EspessuraCapa, l.Fck, l.DiametroPino, l.FuPino, l.EspacamentoPinos) : null));
}

/// <summary>
/// Carga por área (kN/m², em Z, negativa para baixo) nos panos de carga de um caso. Sem <see cref="Panos"/>, vai para todos os
/// panos horizontais (os pisos do gerador), nunca para as fachadas. Carga do mesmo caso no pano é trocada.
/// </summary>
public sealed record PanelLoadOp(string Caso, double Valor, IReadOnlyList<int>? Panos = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (c, ids) = Check(d);
        return [new ProposalChange($"caso {c.Name}, {ids.Count} panos ({string.Join(", ", ids)}), carga por área", "—",
            $"{F(Valor)} kN/m² em Z" + (Math.Abs(Valor) > 100 ? " (valor alto para kN/m²: confira se não veio em N/m² ou kgf/m²)"
                : Valor != 0 && Math.Abs(Valor) < 0.05 ? " (valor baixo para kN/m²: confira se não veio em MPa ou kN/cm²)" : "") + UpwardWarning(c, Valor))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (c, ids) = Check(d);
        return PanelEdits.SetLoad(ids, c.Key, Valor);
    }

    private (LoadCaseEntry Case, IReadOnlyList<int> Ids) Check(ModelDocument d)
    {
        Finite("Carga do pano", Valor);
        var c = d.LoadCases.FirstOrDefault(x => string.Equals(x.Name, Caso, StringComparison.OrdinalIgnoreCase))
            ?? throw new ProposalException($"Não existe o caso de carga \"{Caso}\". Crie antes com acrescentar_caso.");
        if (Panos?.Where(id => !d.LoadPanels.ContainsKey(id)).Select(id => (int?)id).FirstOrDefault() is { } missing)
            throw new ProposalException($"O pano {missing} não existe.");
        IReadOnlyList<int> ids = Panos is { Count: > 0 } ? [.. Panos.Distinct()]
            : [.. d.LoadPanels.Where(p => p.Value.Outline.All(v => Math.Abs(v.Z - p.Value.Outline[0].Z) < 1e-6)).Select(p => p.Key).Order()];
        return ids.Count > 0 ? (c, ids) : throw new ProposalException("Não há pano horizontal no modelo: informe os panos.");
    }
}
