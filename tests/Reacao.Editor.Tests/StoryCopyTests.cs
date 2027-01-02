using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Reaproveitar pavimento (25/12): copiar o andar com lajes, cargas e critérios para outros e propagar uma mudança do
/// pavimento tipo para os iguais. Geometria conferida por contagem e cota (pórtico 4 × 5 m, pé-direito 3 m).
/// </summary>
public class StoryCopyTests
{
    private static readonly Section Sec = SampleModels.Frame().Members.First().Section;
    private static readonly Material Mat = SampleModels.Frame().Members.First().Material;

    /// <summary>Térreo com 4 pilares engastados, 4 vigas e uma laje carregada no piso a 3 m; níveis P1 a P3.</summary>
    private static ModelDocument OneStory(double third = 9)
    {
        var d = ModelDocument.Empty() with
        {
            LoadCases = [new LoadCaseEntry(1, "Sobrecarga", false, 1, ImmutableList<object>.Empty)],
            Levels = [new Level("P1", 3), new Level("P2", 6), new Level("P3", third)],
        };
        Vec3[] c = [new(0, 0, 0), new(4, 0, 0), new(4, 5, 0), new(0, 5, 0)];
        foreach (var p in c)
            d = DrawEdits.AddMember(p, p + new Vec3(0, 0, 3), Sec, Mat).Apply(d);
        for (var i = 0; i < 4; i++)
            d = DrawEdits.AddMember(c[i] + new Vec3(0, 0, 3), c[(i + 1) % 4] + new Vec3(0, 0, 3), Sec, Mat).Apply(d);
        d = DrawEdits.SetSupports(d.Nodes.Values.Where(n => n.Z == 0).Select(n => n.Id).ToList(), SupportType.Fixed).Apply(d);
        d = PlateEdits.AddPlate([.. c.Select(p => p + new Vec3(0, 0, 3))], new PlateSpec(0.12, Mat, 1, SplitMembers: false)).Apply(d);
        return PlateEdits.AddPlatePressure(d.Plates.Keys.Single(), 1, -3).Apply(d);
    }

    [Fact]
    public void Copia_o_pavimento_para_os_de_cima_com_laje_carga_e_pilares()
    {
        var d = OneStory();
        var stories = DrawEdits.Stories(d);
        Assert.Equal(["P1", "P2", "P3"], stories.Select(s => s.Name));
        Assert.Equal(8, DrawEdits.StorySelection(d, stories[0]).Members.Count);

        d = DrawEdits.CopyStory(stories[0], [stories[1], stories[2]], replace: false).Apply(d);
        Assert.Equal(24, d.Members.Count);
        Assert.Equal(16, d.Nodes.Count); // 4 por cota: 0, 3, 6, 9
        Assert.Equal(3, d.Plates.Count);
        Assert.Equal(3, d.LoadCases[0].Loads.OfType<PlatePressure>().Count());
        Assert.Equal(4, d.Supports.Count); // apoio só na base
        Assert.Empty(d.Foundations);
        Assert.Contains(d.Plates.Values, p => p.Outline.All(v => v.Z == 9));
        // Pilar do P3 vai de 6 a 9.
        Assert.Equal(4, d.Members.Values.Count(m => d.Nodes[m.Start.Id].Z == 6 && d.Nodes[m.End.Id].Z == 9));
    }

    // Prédio montado pela tela (02/01/2027): a laje nascia sem nome e a cópia repetia o da origem; agora L{pavimento}{nn},
    // como o "Numerar peças" (NamingEdits.Number), já ao desenhar, ao copiar e ao propagar.
    [Fact]
    public void Lajes_nascem_com_nome_do_pavimento_tambem_nas_copias()
    {
        var d = OneStory();
        Assert.Equal("L101", d.Plates.Values.Single().Name);
        Vec3[] c = [new(4, 0, 3), new(8, 0, 3), new(8, 5, 3), new(4, 5, 3)];
        d = PlateEdits.AddPlate(c, new PlateSpec(0.12, Mat, 1, SplitMembers: false)).Apply(d);
        Assert.Equal(["L101", "L102"], d.Plates.Values.Select(p => p.Name));

        var s = DrawEdits.Stories(d);
        d = DrawEdits.CopyStory(s[0], [s[1], s[2]], replace: false).Apply(d);
        Assert.Equal(["L101", "L102", "L201", "L202", "L301", "L302"], d.Plates.Values.OrderBy(p => p.Outline[0].Z).ThenBy(p => p.Outline[0].X).Select(p => p.Name));

        d = DrawEdits.CopyStory(s[0], [s[1]], replace: true).Apply(d);
        Assert.Equal(["L201", "L202"], d.Plates.Values.Where(p => p.Outline[0].Z == 6).OrderBy(p => p.Outline[0].X).Select(p => p.Name));
        Assert.Equal(6, d.Plates.Values.Select(p => p.Name).Distinct().Count());
    }

    [Fact]
    public void Mudanca_no_pavimento_tipo_propaga_para_os_iguais_sem_duplicar()
    {
        var d = OneStory(third: 9.5);
        var s = DrawEdits.Stories(d);
        d = DrawEdits.CopyStory(s[0], [s[1], s[2]], replace: false).Apply(d);
        // Pé-direito diferente: o P3 (6 → 9,5) recebe pilares de 3,5 m.
        Assert.Equal(4, d.Members.Values.Count(m => d.Nodes[m.Start.Id].Z == 6 && d.Nodes[m.End.Id].Z == 9.5));

        // Muda a seção das vigas do P1 e a carga da laje, e propaga.
        var other = Sec with { Name = "Outra" };
        var beams = d.Members.Values.Where(m => d.Nodes[m.Start.Id].Z == 3 && d.Nodes[m.End.Id].Z == 3).Select(m => m.Id).ToList();
        d = PropertyEdits.SetMembers(beams, new MemberChanges { Section = other }).Apply(d);
        var p1 = d.Plates.Values.Single(p => p.Outline[0].Z == 3).Id;
        var i = d.LoadCases[0].Loads.FindIndex(l => l is PlatePressure pp && pp.Plate == p1);
        d = PropertyEdits.SetLoad(1, i, ((PlatePressure)d.LoadCases[0].Loads[i]) with { Value = -5 }).Apply(d);
        var before = (d.Members.Count, d.Nodes.Count, d.Plates.Count);

        d = DrawEdits.CopyStory(s[0], [s[1], s[2]], replace: true).Apply(d);
        Assert.Equal(before, (d.Members.Count, d.Nodes.Count, d.Plates.Count));
        Assert.Equal(12, d.Members.Values.Count(m => m.Section.Name == "Outra"));
        var pressures = d.LoadCases[0].Loads.OfType<PlatePressure>().ToList();
        Assert.Equal(3, pressures.Count);
        Assert.All(pressures, p => Assert.Equal(-5, p.Value));
        Assert.All(pressures, p => Assert.True(d.Plates.ContainsKey(p.Plate)));
    }
}
