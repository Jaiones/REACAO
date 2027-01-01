using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Modules.Ligacoes;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// 8.4, parte 1: módulo de Ligações em janela própria (ADR 0100). Pórtico do problema 9.10.2 de Pfeil (8. ed.), como em
// ConnectionChecksTests: viga VS 450 × 51 (barra 2) apoiada na mesa do pilar CS 300 × 62 (barra 1), no nó 1.
public sealed class ConnectionsModuleTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    internal static string Frame()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        var n2 = model.AddNode(2, 6, 0, 3);
        var n3 = model.AddNode(3, 0, 0, 0);
        model.AddMember(new Member(1, n3, n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, n2, Profile("VS 450 x 51"), steel));
        return ModelFile.ToJson(model);
    }

    private ConnectionsViewModel Open(params int[] members)
    {
        _s.Vm.Session.OpenJson(Frame());
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [.. members] };
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        return _s.Vm.Connections!;
    }

    private SteelConnection Only() => Assert.Single(_s.Vm.Session.Document.Connections);

    // Cortante acima do atrito (NBR 8800, 6.7.2.3): Verificar oferece o dente e o botão o grava; com ele o aviso some.
    [Fact]
    public void Checking_a_base_that_slides_offers_the_shear_lug()
    {
        var model = ModelFile.FromJson(Frame());
        model.AddSupport(new Support(model.GetNode(3), [true, true, true, true, true, true]));
        model.AddSupport(new Support(model.GetNode(2), [true, true, true, true, false, false]));
        var q = model.AddLoadCase(new LoadCase("Q"));
        q.Add(new NodalLoad(model.GetNode(1), 5, 0, 60)); // arrancamento: sem compressão não há atrito
        model.AddCombination("ELU", (q, 1.0));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [1] };
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        var c = _s.Vm.Connections!;
        c.NewKind = c.NewKinds.Single(k => k.Value == "columnBase");
        c.CreateCommand.Execute(null);
        Assert.False(c.CanAddLug);
        _s.Vm.RunAnalysisNow();
        c.CheckModelCommand.Execute(null);
        Assert.Equal("", c.Error);
        Assert.Contains(c.ModelChecks, r => r.Title.StartsWith("Dente de cisalhamento necessário", StringComparison.Ordinal));
        Assert.True(c.CanAddLug);

        c.AddLugCommand.Execute(null);
        Assert.Equal("", c.Error);
        Assert.NotNull(Assert.IsType<ColumnBaseConnection>(Only()).ShearLug);
        Assert.False(c.CanAddLug);
        _s.Vm.RunAnalysisNow();
        c.CheckModelCommand.Execute(null);
        Assert.False(c.CanAddLug);
        Assert.DoesNotContain(c.ModelChecks, r => r.Title.StartsWith("Dente de cisalhamento necessário", StringComparison.Ordinal));
    }

    // Base de pilar e emenda (formato 23): criar pela seleção, editar os campos e gravar com Aplicar.
    [Fact]
    public void Creates_and_edits_column_bases_and_splices()
    {
        var model = ModelFile.FromJson(Frame());
        var n4 = model.AddNode(4, 0, 0, 6);
        model.AddMember(new Member(3, model.Nodes.First(n => n.Id == 1), n4, model.Members.First().Section, model.Members.First().Material));
        model.AddSupport(new Support(model.Nodes.First(n => n.Id == 3), [true, true, true, true, true, true]));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [1] };
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        var c = _s.Vm.Connections!;

        c.NewKind = c.NewKinds.Single(k => k.Value == "columnBase");
        c.CreateCommand.Execute(null);
        Assert.Equal("", c.Error);
        var b = Assert.IsType<ColumnBaseConnection>(Only());
        Assert.Equal((3, 1), (b.Node, b.Column));
        Assert.StartsWith("Ligação 1 · nó 3 · Base de pilar", c.Rows[0].Label);
        c.Fields.Single(f => f.Key == "base.tp").Text = "31,5";
        Assert.Equal("Placa de base · filete do pilar na placa (mm)", c.Fields.Single(f => f.Key == "base.weldLeg").Label);
        c.Fields.Single(f => f.Key == "base.weldLeg").Text = "8";
        c.Fields.Single(f => f.Key == "lug.depth").Text = "100";
        c.Fields.Single(f => f.Key == "lug.w").Text = "150";
        c.Fields.Single(f => f.Key == "lug.t").Text = "19";
        c.ApplyCommand.Execute(null);
        Assert.Equal("", c.Error);
        b = Assert.IsType<ColumnBaseConnection>(Only());
        Assert.Equal(0.0315, b.PlateThickness, 9);
        Assert.Equal(0.008, b.WeldLeg, 9);
        Assert.Equal(new ShearLug(0.1, 0.15, 0.019), b.ShearLug);
        Assert.Null(b.AnchorArm);

        c.CreateCommand.Execute(null); // mesma base de novo
        Assert.Equal(_s.L.Format("connections.error.baseExists", 3), c.Error);

        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [1, 3] };
        c.NewKind = c.NewKinds.Single(k => k.Value == "splice");
        c.CreateCommand.Execute(null);
        Assert.Equal("", c.Error);
        var splice = Assert.Single(_s.Vm.Session.Document.Connections.OfType<SpliceConnection>());
        Assert.Equal(1, splice.Node);
        Assert.Contains(c.Fields, f => f.Key == "webBolts.rows");
        c.Fields.Single(f => f.Key == "flangeBolts.rows").Text = "3";
        c.ApplyCommand.Execute(null);
        Assert.Equal(3, _s.Vm.Session.Document.Connections.OfType<SpliceConnection>().Single().FlangeBolts.Rows);
    }

    [Fact]
    public void Creates_on_the_selected_beam_and_column_with_the_column_as_support()
    {
        var c = Open(2, 1);
        Assert.Contains("barra 2 apoiada na barra 1, no nó 1", c.SelectionHint);
        c.NewKind = c.Kinds.Single(k => k.Value == "doubleAngle");
        c.CreateCommand.Execute(null);
        Assert.Equal("", c.Error);
        var made = Assert.IsType<DoubleAngleConnection>(Only());
        Assert.Equal((1, 1, 1, 2, SupportFace.ColumnFlange), (made.Id, made.Node, made.SupportingMember, made.SupportedMember, made.Face));
        Assert.Equal(1, c.Selected!.Id);
        // Sugestão pela viga de catálogo, a mesma da frente Ligações.
        var suggested = ConnectionDefaults.DoubleAngle(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document), 1, 1, 1, 2);
        Assert.Equal(suggested.BeamBolts, made.BeamBolts);
        Assert.Equal(suggested.Angles, made.Angles);
        Assert.Contains(c.Fields, f => f.Key == "beamBolts.rows" && f.Text == suggested.BeamBolts.Rows.ToString());

        c.CreateCommand.Execute(null); // mesma viga no mesmo nó
        Assert.Contains("já tem ligação", c.Error);
        Assert.Single(_s.Vm.Session.Document.Connections);
        _s.Vm.Session.History.Undo();
        Assert.Empty(_s.Vm.Session.Document.Connections);
    }

    [Fact]
    public void Without_two_members_at_a_node_explains_what_to_select()
    {
        var c = Open(2);
        Assert.Equal(_s.L["connections.selection.none"], c.SelectionHint);
        c.CreateCommand.Execute(null);
        Assert.Equal(_s.L["connections.selection.none"], c.Error);
        Assert.Empty(_s.Vm.Session.Document.Connections);
    }

    [Fact]
    public void Edits_sizes_type_face_and_roles_each_with_undo()
    {
        var c = Open(1, 2);
        c.NewKind = c.Kinds.Single(k => k.Value == "doubleAngle");
        c.CreateCommand.Execute(null);

        c.Fields.Single(f => f.Key == "beamBolts.rows").Text = "2";
        c.Fields.Single(f => f.Key == "beamBolts.threads").Checked = false;
        c.Fields.Single(f => f.Key == "angles.t").Text = "6,35";
        c.ApplyCommand.Execute(null);
        var a = Assert.IsType<DoubleAngleConnection>(Only());
        Assert.Equal(2, a.BeamBolts.Rows);
        Assert.False(a.BeamBolts.ThreadsInShearPlane);
        Assert.True(a.SupportBolts.ThreadsInShearPlane);
        Assert.Equal(0.00635, a.Angles.Thickness, 1e-12);

        c.Fields.Single(f => f.Key == "angles.t").Text = "x";
        c.ApplyCommand.Execute(null);
        Assert.Contains("valor inválido \"x\"", c.Error);
        Assert.Same(a, Only());

        c.Face = c.Faces.Single(f => f.Value == SupportFace.ColumnWeb);
        Assert.Equal(SupportFace.ColumnWeb, Only().Face);

        c.Kind = c.Kinds.Single(k => k.Value == "shearPlate");
        Assert.IsType<ShearPlateConnection>(Only());
        Assert.Contains(c.Fields, f => f.Key == "plate.t");

        c.SwapCommand.Execute(null);
        Assert.Equal((2, 1), (Only().SupportingMember, Only().SupportedMember));

        _s.Vm.Session.History.Undo();
        _s.Vm.Session.History.Undo();
        Assert.IsType<DoubleAngleConnection>(Only());
        c.DeleteCommand.Execute(null);
        Assert.Empty(_s.Vm.Session.Document.Connections);
        Assert.Null(c.Selected);
    }

    [Fact]
    public void Checks_with_the_typed_shear_like_the_direct_call()
    {
        var c = Open(1, 2);
        c.NewKind = c.Kinds.Single(k => k.Value == "doubleAngle");
        c.CreateCommand.Execute(null);
        c.Shear = "-1";
        c.CheckCommand.Execute(null);
        Assert.Equal(_s.L["connections.error.shear"], c.Error);

        c.Shear = "210";
        c.CheckCommand.Execute(null);
        Assert.Equal("", c.Error);
        // VS 450 × 51: d = 450 mm, t_w = 6,3 mm; CS 300 × 62: t_f = 9,5 mm (ABNT NBR 5884:2013, Tabelas B.1 e B.3).
        var direct = DoubleAngleDesign.Check((DoubleAngleConnection)Only(), 0.0063, "MR250", 0.0095, "MR250", 210, beamDepth: 0.450);
        Assert.Contains(direct.ToText().Split('\n')[0], c.CheckResult);
        Assert.StartsWith(direct.Verdict!.Ok ? "Atende" : "Não atende", c.CheckResult);

        // Resultado por peça (ConnectionParts.ByPart): o maior passo de cada peça, e a vista 3D com as mesmas peças.
        var parts = ConnectionParts.ByPart(Only(), direct).GroupBy(p => p.Part).ToDictionary(g => g.Key, g => g.Max(p => p.Utilization));
        Assert.Equal(parts.Count, c.PartResults.Count);
        Assert.Equal((parts.Values.Max() * 100).ToString("0.0", _s.L.Culture), c.PartResults[0].Utilization);
        Assert.Equal(parts.Keys.Order(), c.Pieces.Utilization!.Keys.Order());
        Assert.Contains(c.PartResults, r => r.Part < 0 && r.Piece == _s.L.Format("connections.part.member", -r.Part));

        // Resultados do modo Cálculo (ADR 0163): máximos por tipo com a verificação que governa, a lista de todas as
        // verificações (ou só as não cumpridas), e a peça escolhida fica destacada.
        Assert.Contains(c.TypeMaxima, t => t.Utilization == c.PartResults[0].Utilization && t.Check.Length > 0);
        Assert.Equal(ConnectionParts.ByPart(Only(), direct).Count, c.Verifications.Count);
        c.OnlyFailing = true;
        Assert.All(c.Verifications, v => Assert.False(v.Ok));
        c.OnlyFailing = false;
        c.SelectedVerification = c.Verifications[^1];
        Assert.Equal(c.Verifications[^1].Part, c.Pieces.Selected);
        Assert.Contains(c.TypeMaxima, t => t.Title == _s.L["connections.results.type.member"]);
        var top = c.PartResults[0];
        c.SelectedPart = top;
        Assert.Equal(ConnectionParts.ByPart(Only(), direct).Count(p => p.Part == top.Part), c.PartSteps.Count);
        Assert.Equal(top.Part, c.Pieces.Selected);
        c.SelectedPart = null;
        Assert.Empty(c.PartSteps);
        Assert.Null(c.Pieces.Selected);

        // Clique na vista: o raio que passa por uma face da chapa escolhe a peça dela na aba Resultados.
        var plate = c.Pieces.Plates.First(p => c.PartResults.Any(r => r.Part == p.Part));
        // A face de fora (a de contato fica atrás de outra peça) e perto de um canto, longe dos parafusos.
        int? Shoot(Vector3[] f, out Vector3 at)
        {
            var middle = new Vector3(f.Average(v => v.X), f.Average(v => v.Y), f.Average(v => v.Z));
            at = f[0] * 0.9 + middle * 0.1;
            var n = Vector3.Cross(f[1] - f[0], f[2] - f[0]).Normalized();
            return c.Pieces.PartAt(at + n * 2, n * -1);
        }

        var center = new Vector3(0, 0, 0);
        Assert.Contains(plate.Faces.Where(f => f.Length >= 3), f => Shoot(f, out center) == plate.Part);
        Assert.Null(c.Pieces.PartAt(center + new Vector3(50, 50, 50), new Vector3(0, 0, 1)));
        c.PickedPart = plate.Part;
        Assert.Equal(plate.Part, c.SelectedPart?.Part);
        Assert.Equal(plate.Part, c.Pieces.Selected);

        // Trocar de ligação e voltar não apaga as cores nem a tabela da última conta.
        var row = c.Selected;
        c.Selected = null;
        c.Selected = row;
        Assert.Equal(parts.Keys.Order(), c.Pieces.Utilization!.Keys.Order());
        Assert.Equal(parts.Count, c.PartResults.Count);
    }

    // Aba Elementos finitos (8.6a, ADR 0162): a rigidez pela malha (ConnectionFem.RotationalStiffness), fora do fio da tela.
    [Fact]
    public async Task Computes_the_rotational_stiffness_by_finite_elements()
    {
        var c = Open(1, 2);
        c.NewKind = c.Kinds.Single(k => k.Value == "endPlate");
        c.CreateCommand.Execute(null);
        await c.FemStiffnessCommand.ExecuteAsync(null);
        Assert.Equal("", c.Error);
        Assert.False(c.FemBusy);

        // Uma conta só (a malha leva dezenas de segundos): o texto traz S_j,ini e uma das três classes da NBR 8800.
        Assert.Matches(@"^Ligação 1: S_j,ini = [\d.]+ kN·m/rad, (rotulada|semirrígida|rígida) pela NBR 8800", c.FemResult);

        // Trocar de ligação limpa o resultado.
        c.Selected = null;
        Assert.Equal("", c.FemResult);
    }

    // Tensões e deformação plástica (8.6a/b, ADR 0162) com uma linha digitada na tabela de esforços.
    [Fact]
    public async Task Runs_stresses_and_plastic_strain_with_the_typed_forces()
    {
        var c = Open(1, 2);
        // Carga elástica, malha grossa e poucos passos: a casca em camadas na malha padrão leva minutos.
        c.MeshSize = 0.06;
        c.PlasticSteps = 3;
        c.NewKind = c.Kinds.Single(k => k.Value == "endPlate");
        c.CreateCommand.Execute(null);
        await c.FemStressCommand.ExecuteAsync(null);
        Assert.Equal(_s.L["connections.error.noForces"], c.Error);

        c.AddForceCommand.Execute(null);
        var row = c.EndForces.Single();
        row.Vz = "20";
        row.My = "10";

        // O modelo muda com a conta no meio: os números não aparecem na ligação editada.
        var stale = c.FemStressCommand.ExecuteAsync(null);
        _s.Vm.Session.History.Execute(ModelEdits.MoveNodes([1], 0, 0, -0.01));
        await stale;
        Assert.Equal(_s.L["connections.fem.changed"], c.FemResult);
        Assert.Empty(c.FemParts);
        _s.Vm.Undo();

        row.N = "x";
        await c.FemStressCommand.ExecuteAsync(null);
        Assert.Equal(_s.L.Format("connections.error.forceRow", row.Combination), c.Error);

        row.N = "0";
        await c.FemStressCommand.ExecuteAsync(null);
        Assert.Equal("", c.Error);
        Assert.StartsWith(row.Combination + ":", c.FemResult);
        Assert.NotEmpty(c.FemParts);
        Assert.Contains(c.FemParts, p => p.Piece == _s.L.Format("connections.part.member", 2));
        Assert.NotNull(c.Pieces.Utilization);
        // A verificação pelos elementos finitos (parafusos, soldas, chapas) vai para a aba Resultados.
        Assert.NotEmpty(c.PartResults);
        Assert.Contains(c.TypeMaxima, t => t.Title == _s.L["connections.results.type.bolts"]);

        // A malha aparece na vista 3D pintada por σ/f_y; desligada, voltam as peças; a deformada desloca os cantos.
        var faces = c.Pieces.FemFaces!;
        Assert.NotEmpty(faces);
        Assert.Equal(_s.L["connections.fem.map.stress"], c.FemMap);
        Assert.Contains(faces, f => f.Fraction > 0);
        c.ShowMesh = false;
        Assert.Null(c.Pieces.FemFaces);
        Assert.False(c.HasFemMap);
        c.ShowMesh = true;
        c.ShowDeformed = true;
        Assert.NotEqual(faces.SelectMany(f => f.Corners), c.Pieces.FemFaces!.SelectMany(f => f.Corners));
        c.ShowDeformed = false;

        await c.FemPlasticCommand.ExecuteAsync(null);
        Assert.Equal("", c.Error);
        Assert.StartsWith(row.Combination + ":", c.FemResult);
        Assert.All(c.FemParts, p => Assert.EndsWith(" %", p.Value));
        c.SelectedPart = c.PartResults[0];
        Assert.NotEmpty(c.PartSteps);

        await c.FemBucklingCommand.ExecuteAsync(null);
        Assert.Equal("", c.Error);
        Assert.StartsWith(row.Combination + ":", c.FemResult);
        Assert.Equal(_s.L["connections.fem.map.buckling"], c.FemMap);
        Assert.True(c.ShowDeformed);
        Assert.Contains(c.Pieces.FemFaces!, f => f.Fraction > 0.5);
    }

    // Aba Cargas (ADR 0163): colar da planilha, com cabeçalho, vírgula decimal e a barra opcional.
    [Fact]
    public void Pastes_forces_from_a_spreadsheet()
    {
        var c = Open(1, 2);
        c.CreateCommand.Execute(null);
        var text = "Comb\tN\tVy\tVz\tT\tMy\tMz\nELU1\t0\t0\t-120,5\t0\t35\t0\r\n1\tELU1\t-300\t0\t10\t0\t0\t0\n";
        Assert.Equal(2, c.PasteForces(text));
        Assert.Equal("", c.Error);
        Assert.Equal(new[] { (2, "ELU1"), (1, "ELU1") }, c.EndForces.Select(r => (r.Member, r.Combination)));
        Assert.Equal((-120.5).ToString("0.0##", _s.L.Culture), c.EndForces[0].Vz);
        Assert.Equal(_s.L.Format("connections.paste.done", 2), c.Status);

        Assert.Equal(0, c.PasteForces("ELU2;0;0;x;0;0;0\n"));
        Assert.Equal(_s.L.Format("connections.error.paste", "ELU2;0;0;x;0;0;0"), c.Error);
        Assert.Equal(0, c.PasteForces("7;ELU2;0;0;0;0;0;0"));
        Assert.Equal(_s.L.Format("connections.error.pasteMember", 7), c.Error);
        Assert.Equal(2, c.EndForces.Count);
    }

    // Memorial da ligação (ADR 0161): a trilha da última verificação vai para um arquivo de texto.
    [Fact]
    public async Task Exports_the_memorial_of_the_last_check_as_text()
    {
        var c = Open(1, 2);
        c.CreateCommand.Execute(null);
        await c.ExportMemorialCommand.ExecuteAsync(null);
        Assert.Equal(_s.L["connections.error.noMemorial"], c.Error);

        c.Shear = "150";
        c.CheckCommand.Execute(null);
        var path = Path.Combine(Path.GetTempPath(), "reacao-memorial-" + Guid.NewGuid().ToString("N") + ".txt");
        _s.Vm.Files = new SaveTo(path);
        try
        {
            await c.ExportMemorialCommand.ExecuteAsync(null);
            Assert.Equal("", c.Error);
            var text = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            Assert.StartsWith(_s.L.Format("connections.memorial.title", c.Rows[0].Label), text);
            Assert.Contains(c.CheckResult.TrimEnd(), text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class SaveTo(string path) : Reacao.App.Services.IFileDialogs
    {
        public Task<string?> PickOpenAsync() => Task.FromResult<string?>(null);

        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);

        public Task<string?> PickExchangeSaveAsync(string suggestedName, string extension) => Task.FromResult<string?>(path);
    }

    // 8.4, parte 2: a vista 3D mostra as chapas do modelo pronto (ConnectionTemplates.ToGeneric) e um trecho de cada barra.
    [Fact]
    public void Shows_the_template_plates_profiles_and_bolts_in_3d()
    {
        var c = Open(2, 1);
        Assert.Same(ConnectionPieces.Empty, c.Pieces);
        c.CreateCommand.Execute(null); // chapa de cisalhamento
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var expected = Reacao.Connections.Model.ConnectionGeometry.Plates(model, Reacao.Connections.Model.ConnectionTemplates.ToGeneric(model, Only()));
        Assert.NotEmpty(expected);
        Assert.Equal(expected.Count, c.Pieces.Plates.Count);
        // Os dois perfis I de catálogo viram sólidos (Part = −barra), sem eixo; os parafusos vêm junto, em cor de aço.
        var generic = Reacao.Connections.Model.ConnectionTemplates.ToGeneric(model, Only());
        Assert.Empty(c.Pieces.Members);
        Assert.Equal(new[] { -2, -1 }, c.Pieces.Steel.Where(p => p.Part < 0).Select(p => p.Part).Order());
        Assert.Equal(Reacao.Connections.Model.ConnectionGeometry.Bolts(model, generic).Select(b => b.Part), c.Pieces.Steel.Where(p => p.Part > 0).Select(p => p.Part));
        Assert.Contains(c.Pieces.Steel, p => p.Part > 0);
        // Os cordões de solda aparecem no desenho, um sólido por operação de solda (João, 20/12).
        Assert.Equal(generic.Operations.OfType<WeldOperation>().Select(w => w.Id).Order(), c.Pieces.Welds.Select(w => w.Part).Distinct().Order());

        c.DeleteCommand.Execute(null);
        Assert.Same(ConnectionPieces.Empty, c.Pieces);
    }

    // Árvore de operações editável (formato 25), como no CYPE Connect: propriedades da operação, ligar/desligar,
    // reordenar e excluir; o modelo pronto passa a genérica na primeira mudança.
    // Prolongamento do pilar (formato 28): nome, campo em mm e volta ao modelo.
    [Fact]
    public void Extend_operation_has_its_name_and_field()
    {
        var op = new ExtendOperation(6, 1, 0.3);
        Assert.Equal("PROLONGAMENTO1", OperationForm.NameOf(op, [op], _s.L));
        var fields = OperationForm.Fields(op, _s.L);
        var f = fields.Single(x => x.Key == "extend");
        Assert.Equal(("300", "mm"), (f.Text, f.Unit));
        f.Text = "450";
        Assert.Equal(0.45, Assert.IsType<ExtendOperation>(OperationForm.Apply(op, fields, _s.L)).Distance, 9);
    }

    [Fact]
    public void Edits_operations_in_the_tree()
    {
        _s.Vm.Session.OpenJson(Frame());
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [2, 1] };
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        var c = _s.Vm.Connections!;
        c.CreateCommand.Execute(null); // chapa de cisalhamento: corte, chapa, parafusos, solda
        Assert.False(c.HasOperation);
        Assert.True(c.ShowConnectionProperties);
        Assert.EndsWith("em CHAPA1, Barra 2", c.Operations[2].Text); // formato 27: a barra entra como −id

        c.SelectedOperation = 1; // a chapa
        Assert.True(c.HasOperation);
        Assert.False(c.ShowConnectionProperties);
        Assert.Equal("9,5", c.OperationFields.Single(f => f.Key == "t").Text);
        c.OperationFields.Single(f => f.Key == "t").Text = "12,5";
        c.OperationFields.Single(f => f.Key == "name").Text = "CHAPA DE ALMA";
        c.OperationFields.Single(f => f.Key == "face").Index = 3; // alma
        c.ApplyOperationCommand.Execute(null);
        Assert.Equal("", c.Error);
        var g = Assert.IsType<GenericConnection>(Only());
        var plate = g.Operations.OfType<PlateOperation>().Single();
        Assert.Equal(0.0125, plate.Thickness, 9);
        Assert.Equal("CHAPA DE ALMA", plate.Name);
        Assert.Equal(PartFace.Web, plate.At.Face);
        Assert.Equal(1, c.SelectedOperation);
        Assert.Equal("CHAPA DE ALMA", c.Operations[1].Name);

        var plates = c.Pieces.Plates.Count;
        c.Operations[3].Enabled = false; // a solda: gravada, fora do 3D e das contas
        Assert.False(Only() is GenericConnection d && d.Operations[3].Enabled);
        c.Operations[1].Enabled = false; // a chapa sai do 3D, e os parafusos que a atravessam também
        Assert.True(c.Pieces.Plates.Count < plates);
        Assert.DoesNotContain(c.Pieces.Steel, p => p.Part > 0);

        c.SelectedOperation = 1;
        c.MoveOperationUpCommand.Execute(null); // a chapa antes do corte: aceita
        Assert.Equal("", c.Error);
        Assert.IsType<PlateOperation>(((GenericConnection)Only()).Operations[0]);
        c.SelectedOperation = 2;
        c.MoveOperationUpCommand.Execute(null); // parafusos antes do corte: aceita
        Assert.Equal("", c.Error);
        Assert.Equal(1, c.SelectedOperation);
        Assert.IsType<BoltOperation>(((GenericConnection)Only()).Operations[1]);

        c.SelectedOperation = 3;
        c.DeleteOperationCommand.Execute(null);
        Assert.Equal(4, ((GenericConnection)Only()).Operations.Count); // com o prolongamento do pilar no topo
        c.OperationFields.Clear();
    }

    // 8.4, parte 2b: a lista de operações e a verificação pelas combinações do modelo, como ConnectionChecks.Run.
    [Fact]
    public void Lists_operations_and_checks_with_the_governing_model_combination()
    {
        var model = ModelFile.FromJson(Frame());
        model.AddSupport(new Support(model.GetNode(3), [true, true, true, true, true, true]));
        model.AddSupport(new Support(model.GetNode(2), [true, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(model.GetMember(2), LoadDirection.GlobalZ, -20));
        model.AddLoadCase(q);
        model.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [2, 1] };
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        var c = _s.Vm.Connections!;
        c.CreateCommand.Execute(null); // chapa de cisalhamento
        Assert.Equal("1 · Corte da barra 2 a 160 mm do nó", c.Operations[0].Text);
        // Topo do pilar: o pilar sobe até a borda de cima da chapa.
        Assert.Equal(["CORTE1", "CHAPA1", "PARAFUSOS1", "SOLDA1", "PROLONGAMENTO1"], c.Operations.Select(o => o.Name));
        Assert.Contains(c.Operations, o => o.Text.Contains("· Chapa de 9,5 mm", StringComparison.Ordinal));
        Assert.Contains(c.Operations, o => o.Text.Contains("parafusos de", StringComparison.Ordinal));
        c.SelectedOperation = 1; // a operação escolhida na lista fica destacada na vista 3D
        Assert.NotNull(c.Pieces.Selected);
        c.SelectedOperation = -1;
        Assert.Null(c.Pieces.Selected);

        c.CheckModelCommand.Execute(null);
        Assert.Equal(_s.L["connections.error.noResults"], c.Error);

        c.FromModelCommand.Execute(null);
        Assert.Equal(_s.L["connections.error.noResults"], c.Error);
        _s.Vm.RunAnalysisNow();
        // Aba Cargas: só traz os esforços, sem verificar.
        c.FromModelCommand.Execute(null);
        Assert.Equal("", c.Error);
        Assert.NotEmpty(c.EndForces);
        Assert.Empty(c.ModelChecks);
        c.CheckModelCommand.Execute(null);
        Assert.Equal("", c.Error);
        var direct = Assert.Single(ConnectionChecks.Run(_s.Vm.LastResults.Model!, new Reacao.Editor.Results.ResultDesignForces(_s.Vm.LastResults)));
        Assert.Equal("ELU", direct.Combination);
        Assert.InRange(direct.Shear, 0.4 * 1.4 * 20 * 6, 0.7 * 1.4 * 20 * 6); // engaste no pilar e apoio simples: 3wL/8 a 5wL/8
        var verdicts = direct.Trail!.All().Where(s => s.Verdict is not null).ToList();
        Assert.Equal(verdicts.Select(s => s.Title), c.ModelChecks.Select(r => r.Title));
        Assert.Contains("ELU", c.ModelCheckHeader);
        Assert.Contains(direct.Shear.ToString("0.0", _s.L.Culture), c.ModelCheckHeader);

        // Esforços nas pontas das duas barras no nó, pelo filtro (ConnectionForces.At, 8.7a).
        var model2 = _s.Vm.LastResults.Model!;
        var forces2 = new Reacao.Editor.Results.ResultDesignForces(_s.Vm.LastResults);
        var expected = ConnectionForces.At(model2, forces2, model2.Connections[0]);
        Assert.Equal(expected.Select(e => (e.Member, e.Combination)), c.EndForces.Select(r => (r.Member, r.Combination)));
        Assert.Equal(new[] { 1, 2 }, c.EndForces.Select(r => r.Member).Distinct().Order());
        Assert.Equal(expected[0].Forces.Vz.ToString("0.0", _s.L.Culture), c.EndForces[0].Vz);
        c.ForceChoice = c.ForceFilters[1];
        Assert.Equal(ConnectionForces.At(model2, forces2, model2.Connections[0], ForceFilter.All).Count, c.EndForces.Count);

        // Esforços editáveis (8.7a): a tabela verifica cada linha da barra apoiada e a maior governa.
        c.CheckForcesCommand.Execute(null);
        Assert.Equal("", c.Error);
        // A tabela verifica cada linha pela cortante e pela normal; os passos do que a articulada não lê (momento...) são só do Run.
        // (o que ela não lê vai aos elementos finitos, com os passos dentro de "ligacao.nao-verificado").
        var worst = verdicts.Where(s => s.Id != "ligacao.momento-na-articulada" && !s.Id.StartsWith("ligacao.nao-verificado", StringComparison.Ordinal) && s != direct.Trail).Max(s => s.Verdict!.Utilization);
        Assert.Contains(worst.ToString("0.00", _s.L.Culture), c.ModelCheckHeader);
        Assert.All(c.EndForces.Where(r => r.Member != model2.Connections[0].SupportedMember), r => Assert.Equal("—", r.Utilization));

        c.AddForceCommand.Execute(null);
        var typed = c.EndForces[^1];
        Assert.Equal(model2.Connections[0].SupportedMember, typed.Member);
        typed.Vz = "5000";
        c.CheckForcesCommand.Execute(null);
        Assert.False(typed.Ok);
        Assert.Contains(typed.Combination, c.ModelCheckHeader);
        var (trail, _) = ConnectionChecks.Check(model2, model2.Connections[0], 5000);
        Assert.Equal(trail!.ToText(), c.CheckResult);

        typed.Vz = "x";
        c.CheckForcesCommand.Execute(null);
        Assert.Equal(_s.L.Format("connections.error.forceRow", typed.Combination), c.Error);
        (typed.Vz, typed.N) = ("10", "12O"); // letra no lugar do zero: a normal não pode virar zero em silêncio
        c.CheckForcesCommand.Execute(null);
        Assert.Equal(_s.L.Format("connections.error.forceRow", typed.Combination), c.Error);
        c.RemoveForceCommand.Execute(typed);
        c.CheckForcesCommand.Execute(null);
        Assert.Equal("", c.Error);
    }

    // 8.4, parte 2b-3: gerar as ligações do modelo (8.7b) e escolher o modelo pronto pela biblioteca (8.7c).
    [Fact]
    public async Task Generates_all_connections_in_one_step_and_picks_templates_from_the_library()
    {
        var model = ModelFile.FromJson(Frame());
        var n4 = model.AddNode(4, 6, 0, 0);
        var column = model.GetMember(1);
        model.AddMember(new Member(3, n4, model.GetNode(2), column.Section, column.Material));
        // Os pilares passam pelos nós da viga (no topo do pilar a geração não põe ligação de alma).
        model.AddMember(new Member(4, model.GetNode(1), model.AddNode(5, 0, 0, 6), column.Section, column.Material));
        model.AddMember(new Member(5, model.GetNode(2), model.AddNode(6, 6, 0, 6), column.Section, column.Material));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        var c = _s.Vm.Connections!;

        // Pelo nó escolhido na estrutura (João, 20/12): só as ligações que faltam nele.
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [1] };
        Assert.Equal(_s.L.Format("connections.selection.nodes", "1"), c.SelectionHint);
        c.CreateCommand.Execute(null);
        Assert.Equal(1, Assert.Single(_s.Vm.Session.Document.Connections).Node);
        c.CreateCommand.Execute(null);
        Assert.Equal(_s.L["connections.generate.noneAt"], c.Status);
        _s.Vm.Session.History.Undo();
        Assert.Empty(_s.Vm.Session.Document.Connections);
        _s.Vm.Interaction.Selection = SelectionSet.Empty;

        // Rígida: chapa de extremidade estendida na mesa do pilar (GeneratePreferred, João 21/12, ADR 0164 item 2);
        // depois volta à articulada parafusada.
        c.GenerateRigid = true;
        await c.GenerateCommand.ExecuteAsync(null);
        Assert.All(_s.Vm.Session.Document.Connections, x => Assert.Contains(Assert.IsType<GenericConnection>(x).Operations, o => o is PlateOperation));
        _s.Vm.Session.History.Undo();
        c.GenerateRigid = false;

        var expected = ConnectionGenerator.GeneratePreferred(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document), new ConnectionPreference());
        await c.GenerateCommand.ExecuteAsync(null);
        // A viga é contínua nos pilares: sai rígida mesmo com a escolha articulada (ADR 0166).
        static string Shape(SteelConnection x) => $"{x.Node}:{x.SupportedMember}:{(x as GenericConnection)?.Template}";
        Assert.Equal(expected.Connections.Select(Shape), _s.Vm.Session.Document.Connections.Select(Shape));
        Assert.All(_s.Vm.Session.Document.Connections, x => Assert.Equal("ExtendedEndPlate", ((GenericConnection)x).Template));
        Assert.Equal(2, _s.Vm.Session.Document.Connections.Count); // a viga nos dois pilares
        Assert.Equal(_s.L.Format("connections.generate.done", 2, expected.Groups.Count), c.Status);
        // O gerador seguiu as pontas da viga (ADR 0166): nada contradiz e Gerar não avisa.
        var after = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        Assert.Empty(ConnectionGenerator.Mismatches(after, after.Connections));
        Assert.Equal("", c.Warning);
        Assert.All(c.Rows, r => Assert.Contains(_s.L.Format("connections.row.group", 1).Trim(), r.Label));
        await c.GenerateCommand.ExecuteAsync(null);
        Assert.Equal(_s.L["connections.generate.none"], c.Status);
        _s.Vm.Session.History.Undo(); // um passo só
        Assert.Empty(_s.Vm.Session.Document.Connections);
        _s.Vm.Session.History.Redo();

        var first = _s.Vm.Session.Document.Connections[0];
        var options = ConnectionLibrary.Options(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document), first.Id, first.Node,
            first.SupportingMember, first.SupportedMember, first.Face);
        // Lista agrupada por classe: título "Viga–pilar" e depois os modelos.
        Assert.True(c.Library[0].IsHeader);
        Assert.Equal(_s.L["connections.class.beamColumn"], c.Library[0].Label);
        var items = c.Library.Where(r => r.IsItem).ToList();
        Assert.Equal(options.Select(o => o.Fits), items.Take(options.Count).Select(r => r.Fits));
        // Depois deles, os modelos prontos clássicos (#560), com o nome e o desenho de cada tipo.
        var classic = ClassicTemplates.Options(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document), first.Id, first.Node,
            first.SupportingMember, first.SupportedMember, first.Face);
        Assert.Equal(classic.Select(o => o.Kind.ToString()), items.Skip(options.Count).Select(r => r.Kind));
        Assert.All(c.Library, r => Assert.DoesNotContain("connections.", r.Label)); // todo tipo tem nome de tela

        // Genérica com o modelo pronto de origem (formato 32): nome e desenho dele na lista de ligações.
        var gen = (GenericConnection)items.Skip(options.Count).First().Connection!;
        _s.Vm.Session.History.Execute(ConnectionEdits.Replace(gen with { Template = "ApexHaunch" }));
        var tagged = Assert.Single(c.Rows, r => r.Id == gen.Id);
        Assert.Equal("ApexHaunch", tagged.Kind);
        Assert.Contains(_s.L["connections.template.ApexHaunch"], tagged.Label);
        _s.Vm.Session.History.Undo();

        // Genérica: modelo de cálculo por barra (esforços e distância da carga), gravado com Aplicar.
        c.UseTemplateCommand.Execute(items.Skip(options.Count).First());
        var supported = _s.Vm.Session.Document.Connections[0].SupportedMember;
        var row = Assert.Single(c.MemberModels, r => r.Member == supported);
        Assert.Equal(ForceComponents.All, row.Forces);
        row.Mx = false;
        row.Distance = "0,1";
        c.ApplyMemberModelsCommand.Execute(null);
        var mm = Assert.Single(((GenericConnection)_s.Vm.Session.Document.Connections[0]).MemberModels!);
        Assert.Equal(new ConnectionMemberModel(supported, ForceComponents.All & ~ForceComponents.Mx, 0.1), mm);
        c.MemberModels[0].Distance = "-1";
        c.ApplyMemberModelsCommand.Execute(null);
        Assert.NotEqual("", c.Error);
        _s.Vm.Session.History.Undo();
        _s.Vm.Session.History.Undo();
        var angles = c.Library.First(r => r.Fits && r.Connection is DoubleAngleConnection);
        c.UseTemplateCommand.Execute(angles);
        Assert.IsType<DoubleAngleConnection>(_s.Vm.Session.Document.Connections[0]);
        c.AutoTemplateCommand.Execute(null);
        Assert.Equal(options.First(o => o.Fits).Connection, _s.Vm.Session.Document.Connections[0]);
    }
}

public class ConnectionsWindowTests
{
    [AvaloniaFact]
    public void Module_opens_in_its_own_window_once()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var main = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        main.Show();
        vm.Session.OpenJson(ConnectionsModuleTests.Frame());
        vm.Interaction.Selection = SelectionSet.Empty with { Members = [1, 2] };
        vm.Registry.Run("model.connections");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        // Abre na estrutura em 3D (seleção da janela principal) e trava a principal enquanto aberta (João, 20/12).
        Assert.True(vm.Connections!.ShowStructure);
        Assert.False(main.IsEnabled);
        var shots0 = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots0))
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Directory.CreateDirectory(shots0);
            main.OwnedWindows.Single().CaptureRenderedFrame()?.Save(Path.Combine(shots0, "ligacoes-estrutura.png"), new PngBitmapEncoderOptions());
        }
        vm.Connections!.CreateCommand.Execute(null);
        Assert.False(vm.Connections.ShowStructure); // a ligação criada vai para a vista dela
        vm.Registry.Run("model.connections"); // a mesma janela
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var module = main.OwnedWindows.Single();
        Assert.Equal("Ligações de aço", module.Title);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && module.CaptureRenderedFrame() is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "ligacoes.png"), new PngBitmapEncoderOptions());
            vm.Connections.SelectedOperation = 1; // propriedades da chapa
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            module.CaptureRenderedFrame()?.Save(Path.Combine(shots, "ligacoes-operacao.png"), new PngBitmapEncoderOptions());
            vm.Connections.SelectedOperation = -1;
            vm.Connections.Shear = "120"; // pinta as peças pelo aproveitamento na vista 3D
            vm.Connections.CheckCommand.Execute(null);
            vm.Connections.SelectedPart = vm.Connections.PartResults[0];
            vm.Connections.IsCalcMode = true; // resultados
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            module.CaptureRenderedFrame()?.Save(Path.Combine(shots, "ligacoes-3d.png"), new PngBitmapEncoderOptions());
            vm.Connections.IsCalcMode = false;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }

        var texts = module.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.Contains(texts, t => t.StartsWith("Ligação 1 · nó 1"));
        // Medidas recolhidas: a lateral fica curta (João, 20/12); abrem pelo cabeçalho.
        Assert.DoesNotContain("Chapa · espessura (mm)", texts);
        Assert.Contains("Medidas e opções", texts);
        foreach (var e in module.GetVisualDescendants().OfType<Expander>())
            e.IsExpanded = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        texts = module.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.Contains("Chapa · espessura (mm)", texts);
        if (!string.IsNullOrEmpty(shots))
            module.CaptureRenderedFrame()?.Save(Path.Combine(shots, "ligacoes-medidas.png"), new PngBitmapEncoderOptions());
        module.Close();
        Assert.True(main.IsEnabled);
        main.Close();
    }

    // A janela guardada era estática: uma esquecida aberta por outra principal (outro teste) era trazida à frente e esta
    // não travava (CI do #1305 e do #1309, conforme a ordem dos testes).
    [AvaloniaFact]
    public void Window_left_open_by_another_main_does_not_skip_the_lock()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        MainWindow Open()
        {
            var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
            var w = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            w.Show();
            vm.Session.OpenJson(ConnectionsModuleTests.Frame());
            vm.Interaction.Selection = SelectionSet.Empty with { Members = [1, 2] };
            vm.Registry.Run("model.connections");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            return w;
        }

        var first = Open();
        var second = Open();
        Assert.False(second.IsEnabled);
        Assert.Single(second.OwnedWindows).Close();
        Assert.True(second.IsEnabled);
        Assert.Single(first.OwnedWindows).Close();
        first.Close();
        second.Close();
    }

    // Chaves dos modelos prontos gerados (GenericConnection.Template, formato 32) que a janela nomeia e desenha.
    internal static readonly string[] Templates =
    [
        "ApexHaunch", "MitredJoint", "DoubleSidedEndPlate", "DoubleSidedClipAngles", "ShearSplice", "EndPlateSplice", "BaseWithTraverses",
        "CornerBase", "CutBase", "Brace", "Gusset", "Crossing", "Direct", "TubeSplice", "BoxSplice", "TubeBase", "AngleBase", "Cleat", "Lap", "Splice", "ThroughPlate", "MomentBeamToBeam", "WeldedShearPlate",
    ];

    // Desenho esquemático de cada tipo na lista (João, 21/12): cada um pinta alguma coisa, e a folha vai para o João.
    [AvaloniaFact]
    public void Draws_a_sketch_for_each_connection_kind()
    {
        var vm = new ConnectionsViewModel(new Localizer("pt-BR"), _ => { });
        var l = new Localizer("pt-BR");
        // Folha por classe (João, 22/12): uma coluna por classe, título e os desenhos dela.
        var sheet = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Margin = new Thickness(16), Spacing = 18 };
        Avalonia.Controls.Documents.TextElement.SetForeground(sheet, Avalonia.Media.Brushes.Black);
        var kinds = vm.NewKinds.Select(k => (k.Value, k.Label))
            .Concat(Enum.GetValues<Reacao.Connections.Model.ClassicKind>().Select(k => (k.ToString(), l["connections.classic." + k])))
            .Concat(Templates.Select(k => (k, l["connections.template." + k])))
            .ToList();
        Assert.All(kinds, k => Assert.Contains(ConnectionSketch.ClassOf(k.Item1), ConnectionSketch.Groups));
        var column = new StackPanel { Spacing = 6 };
        foreach (var cls in ConnectionSketch.Groups)
        {
            if (column.Children.Count > 10)
            {
                sheet.Children.Add(column);
                column = new StackPanel { Spacing = 6 };
            }

            column.Children.Add(new TextBlock { Text = l["connections.class." + cls], FontSize = 16, FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 2) });
            foreach (var k in kinds.Where(k => ConnectionSketch.ClassOf(k.Item1) == cls))
            {
                var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Width = 330 };
                row.Children.Add(new Border
                {
                    BorderBrush = Avalonia.Media.Brushes.LightGray, BorderThickness = new Thickness(1), Background = Avalonia.Media.Brushes.White,
                    Child = new ConnectionSketch { Kind = k.Item1, Width = 112, Height = 88 },
                });
                row.Children.Add(new TextBlock { Text = k.Item2, FontSize = 13.5, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Width = 200, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
                column.Children.Add(row);
            }
        }

        sheet.Children.Add(column);
        var list = sheet;
        var window = new Window { Content = list, Width = 1420, Height = 1300, Background = Avalonia.Media.Brushes.White };
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Assert.Equal(5, vm.NewKinds.Count);
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots))
        {
            Directory.CreateDirectory(shots);
            frame!.Save(Path.Combine(shots, "ligacoes-tipos.png"), new PngBitmapEncoderOptions());
        }

        window.Close();
    }
}

public sealed class ConnectionChoiceScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    // Escolha automática por nó (coordenador, 26/12; ConnectionChoices do #1192): verifica fora do fio da tela, troca só a
    // escolhida e leva o tipo aos encontros iguais que o usuário confirma, num passo só de desfazer.
    [Fact]
    public async Task Chooses_the_connection_by_analysis_and_copies_it_to_equal_junctions()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var q = new LoadCase("Q");
        for (var i = 0; i < 2; i++)
        {
            var top = model.AddNode(10 * i + 1, 0, 5 * i, 3);
            var foot = model.AddNode(10 * i + 2, 0, 5 * i, 0);
            var end = model.AddNode(10 * i + 3, 6, 5 * i, 3);
            model.AddMember(new Member(10 * i + 1, foot, top, P("CS 300 x 62"), steel));
            var beam = new Member(10 * i + 2, top, end, P("VS 450 x 51"), steel) { ConnectionAtStart = EndConnection.Pinned };
            model.AddMember(beam);
            model.AddSupport(new Support(foot, [true, true, true, true, true, true]));
            model.AddSupport(new Support(end, [true, true, true, true, false, false]));
            q.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -20));
        }

        model.AddLoadCase(q);
        model.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [12, 11] };
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        var c = _s.Vm.Connections!;
        c.CreateCommand.Execute(null);
        var first = Assert.Single(_s.Vm.Session.Document.Connections);

        await c.RankChoicesCommand.ExecuteAsync(null);
        Assert.Equal(_s.L["connections.error.noResults"], c.RankStatus);
        _s.Vm.RunAnalysisNow();
        await c.RankChoicesCommand.ExecuteAsync(null);
        Assert.False(c.IsRanking);
        var ok = c.Ranked.TakeWhile(r => r.Ok).ToList();
        Assert.NotEmpty(ok);
        Assert.Equal(ok.Select(r => r.Choice.Mass).Order(), ok.Select(r => r.Choice.Mass)); // do mais leve ao mais pesado
        Assert.All(c.Ranked.Skip(ok.Count), r => Assert.False(string.IsNullOrEmpty(r.Status)));   // recusados dizem por quê
        Assert.Single(_s.Vm.Session.Document.Connections); // nada gravado só por verificar

        c.UseRankedCommand.Execute(ok[0]);
        var used = Assert.Single(_s.Vm.Session.Document.Connections);
        Assert.Equal(first.Id, used.Id);
        var alike = Assert.Single(c.AlikeJunctions);
        Assert.Equal(first.Node == 11 ? 1 : 11, alike.Junction.Node); // o outro pórtico, igual a este
        Assert.True(c.HasAlikeJunctions);

        c.ApplyRankedToAlikeCommand.Execute(null);
        Assert.Equal([1, 11], _s.Vm.Session.Document.Connections.Select(x => x.Node).Order());
        Assert.Equal(_s.L.Format("connections.rank.copied", 1), c.RankStatus);
        _s.Vm.Session.History.Undo(); // um passo só para os encontros iguais
        Assert.Single(_s.Vm.Session.Document.Connections);
    }
}

public sealed class ProjectConnectionsBoardTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    // Ligações do projeto inteiro (coordenador, 26/12; ConnectionChoices.Propose do #1251): os dois pórticos iguais viram um
    // grupo de encontros e um de bases, com aproveitamento; trocar o modelo do grupo refaz as duas; "Ver na estrutura"
    // seleciona os nós; aprovar grava só os grupos marcados, num passo só do desfazer.
    [Fact]
    public async Task Proposes_groups_swaps_a_type_and_approves_the_checked_groups()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var q = new LoadCase("Q");
        for (var i = 0; i < 2; i++)
        {
            var top = model.AddNode(10 * i + 1, 0, 5 * i, 3);
            var foot = model.AddNode(10 * i + 2, 0, 5 * i, 0);
            var end = model.AddNode(10 * i + 3, 6, 5 * i, 3);
            model.AddMember(new Member(10 * i + 1, foot, top, P("CS 300 x 62"), steel));
            var beam = new Member(10 * i + 2, top, end, P("VS 450 x 51"), steel) { ConnectionAtStart = EndConnection.Pinned };
            model.AddMember(beam);
            model.AddSupport(new Support(foot, [true, true, true, true, true, true]));
            model.AddSupport(new Support(end, [true, true, true, true, false, false]));
            q.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -20));
        }

        model.AddLoadCase(q);
        model.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        var c = _s.Vm.Connections!;

        await c.ProposeProjectCommand.ExecuteAsync(null);
        Assert.Equal(_s.L["connections.error.noResults"], c.Error);
        _s.Vm.RunAnalysisNow();
        await c.ProposeProjectCommand.ExecuteAsync(null);
        Assert.True(c.ShowProjectBoard);
        Assert.Empty(_s.Vm.Session.Document.Connections); // nada gravado antes de aprovar
        var beams = c.ProjectGroups.Single(g => g.Junctions.Count > 0);
        Assert.Equal(2, beams.Connections.Count); // os dois encontros iguais num grupo
        Assert.True(beams.Ok, beams.Utilization);
        Assert.StartsWith("máx. ", beams.Utilization, StringComparison.Ordinal);

        // Os tipos para trocar chegam depois, fora do fio da tela.
        for (var k = 0; k < 200 && !beams.CanSwap; k++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(beams.CanSwap);
        var other = beams.Alternatives.First(a => a.Name != beams.Name);
        beams.Alternative = other;
        for (var k = 0; k < 200 && beams.Name != other.Name && !c.ProjectStatus.Contains(other.Label, StringComparison.Ordinal); k++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(other.Name, beams.Name);
        Assert.Equal(2, beams.Connections.Count);

        c.ShowGroupCommand.Execute(beams);
        Assert.False(c.ShowProjectBoard);
        Assert.True(c.ShowStructureView);
        Assert.Equal([1, 11], _s.Vm.Interaction.Selection.Nodes.Order());
        c.OpenProjectBoardCommand.Execute(null);
        Assert.True(c.ShowProjectBoard);

        // Só os encontros: as bases ficam desmarcadas.
        foreach (var g in c.ProjectGroups.Where(g => g != beams))
            g.Chosen = false;
        var beforeApproval = _s.Vm.Session.History.Current;
        c.ApproveProjectCommand.Execute(null);
        // Aprovar os grupos marcados é um passo só de desfazer e de refazer.
        var approved = _s.Vm.Session.History.Current;
        Assert.True(_s.Vm.Session.History.Undo());
        Assert.Same(beforeApproval, _s.Vm.Session.History.Current);
        Assert.True(_s.Vm.Session.History.Redo());
        Assert.Same(approved, _s.Vm.Session.History.Current);
        var saved = _s.Vm.Session.Document.Connections;
        Assert.Equal(2, saved.Count);
        Assert.Equal([1, 11], saved.Select(x => x.Node).Order());
        Assert.False(c.HasProjectProposal);

        // Refazer pendentes (ConnectionChoices.Redo do #1305): as gravadas atendem, nada a refazer e nada muda.
        await c.RedoProjectCommand.ExecuteAsync(null);
        Assert.Equal(_s.L["connections.project.redoNone"], c.ProjectStatus);
        Assert.False(c.ShowProjectBoard);
        Assert.Equal(saved, _s.Vm.Session.Document.Connections);

        // Parar: a proposta para sem gravar, e o andamento chega à barra enquanto roda.
        var progress = new List<double>();
        c.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(c.ProjectProgress)) progress.Add(c.ProjectProgress); };
        var run = c.ProposeProjectCommand.ExecuteAsync(null);
        Assert.True(c.IsProposingProject);
        c.StopProjectCommand.Execute(null);
        await run;
        Assert.Equal(_s.L["connections.project.stopped"], c.ProjectStatus);
        Assert.False(c.HasProjectProposal);
        Assert.Equal(saved, _s.Vm.Session.Document.Connections);
        await c.ProposeProjectCommand.ExecuteAsync(null); // padroniza com 10 % (padrão)
        Assert.Contains(progress, v => v > 0);
        Assert.True(c.HasProjectProposal);
        c.CancelProjectCommand.Execute(null);
        _s.Vm.Session.History.Undo();
        Assert.Empty(_s.Vm.Session.Document.Connections);
    }
}

// Quadro das ligações do projeto na janela de verdade, num galpão gerado e calculado. Com REACAO_SCREENSHOTS, grava a janela.
public sealed class ProjectConnectionsBoardWindowTests
{
    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Shed_board_shows_groups_with_utilization()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-quadro-" + Guid.NewGuid().ToString("N"));
        var vm = new Reacao.App.ViewModels.MainWindowViewModel(Reacao.App.Localization.Localizer.Instance,
            new Reacao.App.Settings.UserSettingsStore(Path.Combine(dir, "settings.json")), (Reacao.App.App)Avalonia.Application.Current!);
        var w = new Reacao.App.Views.MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        w.Show();
        void Pump(Task t)
        {
            var limit = DateTime.UtcNow.AddSeconds(240);
            while (!t.IsCompleted && DateTime.UtcNow < limit)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }

            Assert.True(t.IsCompleted);
            t.GetAwaiter().GetResult();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.True(g.Generate(), g.Summary);
        Pump(vm.RunAnalysisAsync());
        vm.Registry.Run("model.connections");
        var c = vm.Connections!;
        Pump(c.ProposeProjectCommand.ExecuteAsync(null));
        Assert.True(c.ShowProjectBoard);
        Assert.NotEmpty(c.ProjectGroups);
        Pump(Task.Delay(3000));
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots))
        {
            Directory.CreateDirectory(shots);
            foreach (var o in w.OwnedWindows)
                o.CaptureRenderedFrame()?.Save(Path.Combine(shots, "ligacoes-projeto-quadro.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        w.Close();
    }
}
