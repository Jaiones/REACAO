using System.Runtime.CompilerServices;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Na troca por grupo, a barra sem esforço em nenhuma combinação (o tirante que nunca traciona) sai como SEM_ESFORCOS e
/// não segura o grupo: o grupo acha perfil pelas outras barras.
/// </summary>
public sealed class GroupOptimizerIdleTests
{
    private static string Example(string name, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", name));

    // Esforços da análise, com uma barra zerada em todas as combinações.
    private sealed class Idle(IDesignForces inner, int idle) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => inner.Combinations;

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == idle ? inner.Stations(memberId, combination).Select(f => new SectionForces(f.X, 0, 0, 0, 0, 0, 0)).ToList()
            : inner.Stations(memberId, combination);
    }

    [Fact]
    public void Barra_sem_esforcos_nao_impede_o_grupo()
    {
        var doc = ModelBridge.FromModel(ModelFile.Load(Example("galpao-20x18.reacao")));
        var group = GroupOptimizer.ByRole(doc).First(g => g.Members.Count > 1);
        var idle = group.Members[0];

        var r = GroupOptimizer.Run(doc, [group], d => GroupOptimizer.Analyze(d) is { } f ? new Idle(f, idle) : null,
            cancellationToken: TestContext.Current.CancellationToken);

        var choice = Assert.Single(r.Groups);
        Assert.True(choice.Ok);
        Assert.Contains(idle, choice.Members);
    }

    /// <summary>
    /// Cálculo que volta sem combinações (recusado por falta de memória, galpão com ponte rolante): a troca tenta de novo
    /// depois de soltar o anterior e, se não der, diz que parou, em vez de "perfis estáveis" com todos os grupos reprovando.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public void Calculo_recusado_tenta_de_novo_e_diz_que_parou(int refused)
    {
        var doc = ModelBridge.FromModel(ModelFile.Load(Example("galpao-20x18.reacao")));
        var group = GroupOptimizer.ByRole(doc).First(g => g.Members.Count > 1);
        var calls = 0;

        var r = GroupOptimizer.Run(doc, [group], d => calls++ < refused ? new Empty() : GroupOptimizer.Analyze(d), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(refused == 1, r.Blocked is null);
        Assert.Equal(refused == 1, Assert.Single(r.Groups).Ok);
        Assert.Equal(refused == 1, r.Converged);
        if (refused > 1)
            Assert.Equal(r.Blocked, r.Groups[0].Reason);
    }

    // Esforços da análise, com momento no eixo fraco somado nas barras dadas.
    private sealed class Lateral(IDesignForces inner, IReadOnlySet<int> line, double mz) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => inner.Combinations;

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            line.Contains(memberId) ? inner.Stations(memberId, combination).Select(f => new SectionForces(f.X, f.N, f.Vy, f.Vz, f.T, f.My, f.Mz + mz)).ToList()
            : inner.Stations(memberId, combination);
    }

    /// <summary>
    /// Terça do beiral com vento forte: nenhuma Ue do catálogo leva o momento de 12 kN·m no eixo fraco, e a W 150 x 22,5
    /// leva (Z_y = 77,9 cm³). Só a linha dela passa a W, e as outras seguem na Ue.
    /// </summary>
    [Fact]
    public void Linha_de_terca_que_nenhuma_Ue_atende_passa_a_W()
    {
        var doc = ModelBridge.FromModel(ModelFile.Load(Example("galpao-20x18.reacao")));
        // O exemplo tem terça de U laminado: troca pela Ue.
        var ue = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == "Ue 200 x 75 x 25 x 2,65").ToCoreSection(BendingAxis.X);
        doc = PropertyEdits.SetMembers(doc.Members.Values.Where(m => m.Section.Name == "U 152 x 12,2").Select(m => m.Id).ToList(), new MemberChanges { Section = ue }).Apply(doc);
        var group = GroupOptimizer.ByRole(doc).First(g => g.Name.StartsWith("Purlin", StringComparison.Ordinal) && !g.Name.Contains("girado", StringComparison.Ordinal));
        var z = group.Members.Select(id => doc.Members[id]).MinBy(m => m.Start.Z)!;
        var line = group.Members.Where(id => doc.Members[id] is { } m && Math.Abs(m.Start.Z - z.Start.Z) < 1e-6 && Math.Abs(m.End.Z - z.Start.Z) < 1e-6
            && (Math.Abs(m.Start.X - z.Start.X) < 1e-6 && Math.Abs(m.End.X - z.Start.X) < 1e-6 || Math.Abs(m.Start.Y - z.Start.Y) < 1e-6 && Math.Abs(m.End.Y - z.Start.Y) < 1e-6)).ToHashSet();
        Assert.InRange(line.Count, 1, group.Members.Count - 1);

        // O momento entra numa barra só: a linha inteira troca junto.
        var r = GroupOptimizer.Run(doc, [group], d => GroupOptimizer.Analyze(d) is { } f ? new Lateral(f, new HashSet<int> { z.Id }, 12) : null,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(r.Groups.Count == 2, $"{r.Groups[0].Before}: {r.Groups[0].Reason}");
        Assert.All(r.Groups, g => Assert.True(g.Ok, g.Reason));
        var w = Assert.Single(r.Groups, g => g.After.StartsWith("W ", StringComparison.Ordinal));
        Assert.Equal(line.Order(), w.Members.Order());
        Assert.StartsWith("Ue", w.Before);
        var after = r.Edit.Apply(doc);
        Assert.All(line, id => Assert.Equal(w.After, after.Members[id].Section.Name));
        Assert.All(group.Members.Except(line), id => Assert.StartsWith("Ue", after.Members[id].Section.Name));
    }

    private sealed class Empty : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => [];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => [];
    }
}
