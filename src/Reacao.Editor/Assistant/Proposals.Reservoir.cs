using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Caixa d'água ou reservatório apoiado na laje (NBR 6120:2019, Tabela 10, barrilete: a carga do reservatório vai na projeção
/// dele): pano na base com (γ_w·V + peso vazio)/A, num caso variável com ψ = 1,0 (NBR 8681, Tabela 6, nota de silos e
/// reservatórios). Sem a classe, o caso levava os ψ do uso do prédio (0,5 a 0,8) e a água cheia entrava reduzida.
/// </summary>
/// <param name="Contorno">Cantos da base [x, y, z] em m, no plano da laje.</param>
/// <param name="Litros">Volume de água, L.</param>
/// <param name="PesoVazio">Peso da caixa vazia e da base, kN (0 se desprezado).</param>
/// <param name="Caso">Caso de carga; criado como variável com ψ de reservatório, se faltar.</param>
public sealed record ReservoirLoadOp(IReadOnlyList<double[]> Contorno, double Litros, double PesoVazio = 0, string Caso = "Reservatório") : ProposalOperation
{
    /// <summary>Peso específico da água, kN/m³.</summary>
    public const double WaterWeight = 10;

    /// <summary>Classe de ψ da NBR 8681 para silos e reservatórios.</summary>
    public const string PsiClass = "silo-reservatorio";

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (outline, area, q) = Check();
        var name = Name();
        List<ProposalChange> changes = [new($"caso {name}, reservatório de {F(Litros)} L", "—",
            $"pano de {F(area)} m² com {F(q)} kN/m² para baixo = ({F(WaterWeight)} kN/m³ · {F(Litros / 1000)} m³ + {F(PesoVazio)} kN) / {F(area)} m², total {F(q * area)} kN")];
        if (d.LoadCases.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            if (existing.Nature != LoadNature.Variable || existing.PsiClass != PsiClass)
                changes.Add(new("aviso", "—", $"o caso {existing.Name} já existe e não é variável com ψ de reservatório (1,0): a água cheia pode entrar reduzida nas combinações; use outro nome de caso"));
        }
        else
            changes.Add(new("caso novo", "—", $"{name}: variável, ψ₀ = ψ₁ = ψ₂ = 1,0 (NBR 8681, Tabela 6, silos e reservatórios)"));
        var off = Reacao.Core.Preprocessing.PanelLoadDistribution.OffPlane(ModelBridge.ToModel(d), new LoadPanel(0, [.. outline.Select(p => new Vector3(p.X, p.Y, p.Z))]));
        if (off.Count > 0)
            changes.Add(new("aviso", "—", $"{off.Count} barra(s) dentro da base ficam fora do plano dela e não recebem carga: confira a cota dos cantos"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (outline, _, q) = Check();
        var name = Name();
        return new EditCommand("edit.reservoirLoad", doc =>
        {
            var c = doc.LoadCases.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (c is null)
            {
                c = new LoadCaseEntry(doc.NextLoadCaseKey, name, false, 1.0, ImmutableList<object>.Empty) { Nature = LoadNature.Variable, PsiClass = PsiClass };
                doc = doc with { LoadCases = doc.LoadCases.Add(c), NextLoadCaseKey = doc.NextLoadCaseKey + 1 };
            }

            return PanelEdits.Add(outline, PanelDistribution.TwoWay, null, c.Key, -q).Apply(doc);
        }, 1);
    }

    private string Name() => string.IsNullOrWhiteSpace(Caso) ? "Reservatório" : Caso.Trim();

    private (List<Vec3> Outline, double Area, double Q) Check()
    {
        if (Contorno is not { Count: >= 3 } || Contorno.Any(p => p is not { Length: 3 }))
            throw new ProposalException("Informe os cantos da base do reservatório, cada um [x, y, z] em m.");
        Finite("Reservatório", [.. Contorno.SelectMany(p => p), Litros, PesoVazio]);
        if (Litros <= 0 || Litros > 1_000_000)
            throw new ProposalException("Volume de água em litros, acima de 0 e até 1.000.000 L.");
        if (PesoVazio < 0)
            throw new ProposalException("Peso da caixa vazia não pode ser negativo.");
        List<Vec3> outline = [.. Contorno.Select(p => new Vec3(p[0], p[1], p[2]))];
        if (PanelEdits.Problems(outline, PanelDistribution.TwoWay, null) is { Count: > 0 } problems)
            throw new ProposalException(problems[0]);
        var area = PlaneGeometry.Area([.. outline.Select(p => new Vector3(p.X, p.Y, p.Z))]);
        if (Math.Abs(PlaneGeometry.Normal([.. outline.Select(p => new Vector3(p.X, p.Y, p.Z))]).Z) < 0.99)
            throw new ProposalException("A base do reservatório precisa ser horizontal.");
        return (outline, area, (WaterWeight * Litros / 1000 + PesoVazio) / area);
    }
}
