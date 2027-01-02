using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Botão Geradores: janela do pórtico plano com GeneratorEdits, um passo do desfazer (issue #121).</summary>
public sealed class GeneratorsWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Plane_frame_is_generated_from_the_window_as_one_undo_step()
    {
        await _s.Vm.OpenExampleAsync();
        var before = _s.Vm.Session.Document;
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        Assert.Contains(g, _s.Vm.Dock.Views!.VisibleDockables!);

        // Padrão "3x6 8" e "4,5 3,5": 4 vãos × 2 pavimentos = 10 pilares e 8 vigas, 5 apoios.
        Assert.Equal([6.0, 6, 6, 8], g.Spans);
        Assert.Equal([4.5, 3.5], g.Heights);
        Assert.Equal("4 vão(s) × 2 pavimento(s): 18 barras, 15 nós, 5 apoios.", g.Summary);
        g.OriginY = "30"; // longe do galpão de exemplo
        g.Direction = g.Directions.Single(d => (bool)d.Value == false);
        g.Support = g.Supports.Single(s => (SupportType)s.Value == SupportType.Pinned);
        g.Material = g.Materials.First(m => m.Name == "ASTM A36");
        Assert.True(g.CanGenerate);
        Assert.True(g.Generate());

        var d = _s.Vm.Session.Document;
        Assert.Equal(before.Members.Count + 18, d.Members.Count);
        var bases = d.Nodes.Values.Where(n => n.Y == 30 && n.Z == 0).Select(n => n.Id).ToList();
        Assert.Equal(5, bases.Count);
        Assert.All(bases, id => Assert.Equal([true, true, true, false, false, false], d.Supports[id].Fixes));
        Assert.All(d.Members.Values.Where(m => m.Start.Y == 30), m => Assert.Equal("ASTM A36", m.Material.Name));
        Assert.Equal("Desfazer: gerar pórtico (18 barras)", _s.Vm.UndoDetail);
        Assert.Contains("18 barras", g.Message);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(before.Members.Count, _s.Vm.Session.Document.Members.Count);
        Assert.Equal(before.Nodes.Count, _s.Vm.Session.Document.Nodes.Count);
    }

    // Prédio pela tela (GeneratorEdits.SpaceFrame): o usuário novo monta o pórtico espacial sem desenhar pórtico a pórtico.
    [Fact]
    public void Building_is_generated_from_an_empty_project_as_one_undo_step()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        Assert.True(g.IsSpace);
        (g.SpansText, g.SpansYText, g.HeightsText) = ("3x6", "2x5", "3x3");

        // 4 × 3 = 12 pilares por pavimento em 3 pavimentos; vigas: 3·3 em X e 4·2 em Y por pavimento.
        // Três pavimentos: mais que os dois da galeria, com os perfis padrão.
        Assert.Equal("3 vão(s) em X × 2 em Y × 3 pavimento(s): 87 barras, 12 pilares por pavimento. " + _s.L["gen.warn.defaults"], g.Summary);
        Assert.Equal(4 * 3 + 3 * 3, g.Lines.Count); // esboço: o pórtico do primeiro eixo
        Assert.True(g.Generate());
        var d = _s.Vm.Session.Document;
        Assert.Equal(87, d.Members.Count);
        Assert.Equal(12, d.Supports.Count);
        Assert.Equal(3 * 2 * 3 + 2 * (3 + 2) * 3, d.LoadPanels.Count); // pisos e cobertura por vão, fachadas por vão e pavimento

        // Sem vento gravado (V0 vazio não abre de novo); a tela do vento põe só o envelope: os 2 pisos internos ficam fora.
        Assert.Null(d.Wind);
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        _s.Vm.Wind!.V0 = "30";
        _s.Vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal(d.LoadPanels.Count - 3 * 2 * 2, _s.Vm.Session.Document.Wind!.Panels!.Count);
        _s.Vm.Registry.Run("edit.undo");

        g.SpansYText = "2x";
        Assert.False(g.CanGenerate);
        Assert.StartsWith("Vãos ao longo de Y (m): ", g.Summary, StringComparison.Ordinal);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Empty(_s.Vm.Session.Document.Members);
        Assert.Empty(_s.Vm.Session.Document.LoadPanels);
    }

    // Galpão pela tela (ADR 0094, GeneratorEdits.Shed): usuário novo monta o galpão sem desenhar barra a barra.
    [Fact]
    public void Shed_is_generated_from_an_empty_project_as_one_undo_step()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.True(g.IsShed);
        Assert.StartsWith("U", g.PurlinSection!.Name, StringComparison.Ordinal);
        Assert.Equal("Redondo 15,88", g.BraceSection!.Name); // X de barra redonda no galpão (a cantoneira reprovava na esbeltez)

        // 20 m de vão, 5 módulos de 6 m, pilar 6 m, cumeeira 7,5 m, 4 trechos por água, 1 linha de correntes e 3 trechos de
        // longarina (padrões da galeria que atendem, GalleryDefaultsTests): as mesmas linhas do Editor.
        var lines = GeneratorEdits.ShedLines(new(0, 0, 0), 20, [6, 6, 6, 6, 6], 6, 7.5, 4, 1, 3);
        Assert.StartsWith($"6 pórtico(s): {lines.Count} barras,", g.Summary, StringComparison.Ordinal);
        Assert.Equal(4 + 8 + 4, g.Lines.Count); // esboço: pilares (divididos no pé do X, 5 cm acima da base), as duas águas e as longarinas do primeiro pórtico
        Assert.True(g.Generate());
        var d = _s.Vm.Session.Document;
        Assert.Equal(lines.Count, d.Members.Count);
        Assert.Equal(12, d.Supports.Count);
        Assert.True(g.ShedPanels);
        Assert.Equal(6, d.LoadPanels.Count); // duas paredes laterais, dois oitões e as duas águas: o vento já tem onde agir
        Assert.Contains(d.Members.Values, m => m.Section.Name == g.PurlinSection.Name);

        g.ShedRidgeText = "5";
        Assert.False(g.CanGenerate);
        Assert.Contains("cumeeira", g.Summary);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Empty(_s.Vm.Session.Document.Members);
        Assert.Empty(_s.Vm.Session.Document.LoadPanels);
    }

    // Linhas de corrente (pedido da frente Catálogo, GeneratorEdits.Shed com sagRods): campo vazio ou 0 = sem correntes.
    [Fact]
    public void Shed_with_sag_rods_and_girts_asks_for_their_sections_and_generates_them()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.True(g.HasSagRods && g.HasGirts); // a galeria já traz 1 linha de correntes e 3 trechos de longarina
        g.ShedSagRodsText = "0";
        g.ShedGirtsText = "0";
        Assert.False(g.HasSagRods);

        g.ShedSagRodsText = "x";
        Assert.False(g.CanGenerate);
        g.ShedSagRodsText = "1";
        Assert.True(g.HasSagRods);
        Assert.NotNull(g.SagRodSection);
        var lines = GeneratorEdits.ShedLines(new(0, 0, 0), 20, [6, 6, 6, 6, 6], 6, 7.5, 4, 1);
        var rods = lines.Count(l => l.SagRod);
        Assert.True(rods > 0);
        Assert.EndsWith($"Mais {rods} barras de corrente (só tração).", g.Summary, StringComparison.Ordinal);

        Assert.True(g.Generate());
        Assert.Equal(lines.Count, _s.Vm.Session.Document.Members.Count);
        _s.Vm.Registry.Run("edit.undo");

        // Longarinas: 3 trechos por parede dão duas linhas (1/3 e 2/3 da altura), com a seção da terça por padrão.
        g.ShedGirtsText = "3";
        Assert.True(g.HasGirts);
        Assert.Equal("Ue 250 x 85 x 25 x 3,00", g.GirtSection!.Name);
        lines = GeneratorEdits.ShedLines(new(0, 0, 0), 20, [6, 6, 6, 6, 6], 6, 7.5, 4, 1, 3);
        Assert.Contains($"Mais {lines.Count(l => l.Girt)} longarinas de fechamento.", g.Summary, StringComparison.Ordinal);
        Assert.True(g.Generate());
        Assert.Equal(lines.Count, _s.Vm.Session.Document.Members.Count);
        _s.Vm.Registry.Run("edit.undo");

        // Pilaretes nos oitões, com a seção do pilar por padrão; terças biapoiadas já vêm marcadas.
        Assert.True(g.ShedSimplePurlins);
        g.ShedGableEnds = true;
        Assert.Equal(g.ColumnSection, g.GablePostSection);
        lines = GeneratorEdits.ShedLines(new(0, 0, 0), 20, [6, 6, 6, 6, 6], 6, 7.5, 4, 1, 3, gableEnds: true);
        Assert.Contains($"Mais {lines.Count(l => l.Post)} pilaretes nos oitões.", g.Summary, StringComparison.Ordinal);
        g.ShedGablePostsText = "3"; // ímpar: o pilarete do meio cairia sob a cumeeira
        Assert.False(g.CanGenerate);
        g.ShedGablePostsText = "0";
        Assert.True(g.Generate());
        // Mesmo resultado do Editor (as longarinas do oitão se dividem nos pilaretes ao unir os nós).
        var expected = GeneratorEdits.Shed(new(0, 0, 0), 20, [6, 6, 6, 6, 6], 6, 7.5, 4, g.ColumnSection!, g.BeamSection!, g.PurlinSection!,
            g.BraceSection!, g.Material!, SupportType.Fixed, true, 1, g.SagRodSection, 3, g.GirtSection, true, g.GablePostSection, true)
            .Apply(Reacao.Editor.Document.ModelDocument.Empty());
        Assert.Equal(expected.Members.Count, _s.Vm.Session.Document.Members.Count);
    }

    // Teste de usuário novo (22/12): a treliça só existia pelo assistente; agora está na galeria, com tesoura triangular.
    [Fact]
    public void Truss_is_generated_from_the_gallery_as_a_triangular_roof_truss()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "truss");
        Assert.True(g.IsTruss);
        Assert.False(g.HasColumns);

        // Howe de 12 m em 6 painéis, apoio 0 e 2 m no meio: as mesmas linhas do Editor.
        var lines = GeneratorEdits.TrussLines(new(0, 0, 0), TrussPattern.Howe, 12, 6, 0, 2);
        Assert.Equal(lines.Count, g.Lines.Count);
        Assert.StartsWith($"{lines.Count} barras e ", g.Summary, StringComparison.Ordinal);

        // Madeira troca os perfis de aço pelas seções retangulares usuais.
        g.Material = g.Materials.First(m => m.Kind == MaterialKind.Timber);
        Assert.Equal("Mad 6x16", g.BeamSection!.Name);
        Assert.Equal("Mad 6x12", g.BraceSection!.Name);

        g.TrussPanelsText = "5";
        Assert.False(g.CanGenerate);
        Assert.Contains("par", g.Summary);
        g.TrussPanelsText = "6";

        Assert.True(g.Generate());
        var d = _s.Vm.Session.Document;
        Assert.Equal(lines.Count, d.Members.Count);
        Assert.Equal(2, d.Supports.Values.Count(x => x.Fixes[2])); // rótula e rótula móvel; os demais nós só travados fora do plano
        Assert.Equal(d.Nodes.Count, d.Supports.Count);
        Assert.Contains(d.Members.Values, m => m.Section.Name == g.BraceSection!.Name);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Empty(_s.Vm.Session.Document.Members);
    }

    // Tela do gerador de torre (25/12): as mesmas barras do GeneratorEdits.Tower, com prévia, e um passo do desfazer.
    [Fact]
    public void Tower_is_generated_from_the_gallery_with_a_preview()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "tower");
        Assert.True(g.IsTower);
        Assert.True(g.HasBrace);

        // Quadrada de 15 m em 6 painéis, face de 3 m na base e 1,5 m no topo, diagonais em K.
        g.Bracing = g.Bracings.Single(b => (TowerBracing)b.Value == TowerBracing.K);
        var lines = GeneratorEdits.TowerLines(new(0, 0, 0), 4, 3, 1.5, 15, 6, TowerBracing.K);
        Assert.Equal(lines.Count, g.Lines.Count);
        Assert.Equal(24, g.Lines.Count(l => l.IsColumn));
        Assert.Equal(3, Assert.Single(g.Spans), 9);
        Assert.Equal([15.0], g.Heights);
        Assert.StartsWith($"{lines.Count} barras: 24 montantes, 48 horizontais e 48 diagonais", g.Summary, StringComparison.Ordinal);

        g.TowerSidesText = "2";
        Assert.False(g.CanGenerate);
        Assert.Contains("3 a 12 lados", g.Summary);
        g.TowerSidesText = "4";

        Assert.True(g.CanGenerate);
        Assert.True(g.Generate());
        var d = _s.Vm.Session.Document;
        Assert.Equal(lines.Count, d.Members.Count);
        Assert.Equal(4, d.Supports.Count);
        Assert.Contains(d.Members.Values, m => m.Section.Name == g.BraceSection!.Name);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Empty(_s.Vm.Session.Document.Members);
    }

    [Fact]
    public async Task Invalid_input_blocks_generate_and_says_why()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        var count = _s.Vm.Session.Document.Members.Count;

        g.SpansText = "3x0";
        Assert.False(g.CanGenerate);
        Assert.StartsWith("Vãos (m): ", g.Summary, StringComparison.Ordinal);
        Assert.False(g.Generate());
        Assert.Equal(count, _s.Vm.Session.Document.Members.Count);

        g.SpansText = "6";
        g.OriginZ = "abc";
        Assert.Equal("Origem: digite três números.", g.Summary);

        // Sem limite de barras desde 08/12/2026 (pedido do João, ADR 0094): 401·3 pilares + 400·3 vigas.
        g.OriginZ = "0";
        g.SpansText = "400x1";
        g.HeightsText = "3x3";
        Assert.True(g.CanGenerate);
        Assert.Equal(401 * 3 + 400 * 3, g.Lines.Count);
    }
}
