using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Ligações clássicas montadas como genérica (ADR 0164): chapa de extremidade estendida, viga soldada no pilar, assento e tê.</summary>
public class ClassicTemplatesTests
{
    // VS 450 × 51: d = 450 mm, b_f = 200 mm, t_f = 9,5 mm; CS 300 × 62: d = 300 mm (ABNT NBR 5884:2013).
    private const double H = 0.45, Tf = 0.0095;

    /// <summary>Viga no topo do pilar: o pilar termina no nó 1.</summary>
    internal static StructuralModel Top(Section? beam = null)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var top = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), top, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, top, model.AddNode(2, 6, 0, 3), beam ?? Profile("VS 450 x 51"), steel));
        return model;
    }

    private static (double Min, double Max) Span(PartSolid s, Func<Vector3, double> axis)
    {
        var all = s.Faces.SelectMany(f => f).Select(axis).ToList();
        return (all.Min(), all.Max());
    }

    [Fact]
    public void Chapa_estendida_passa_da_mesa_de_cima_com_uma_linha_de_parafusos_fora()
    {
        // Pilar contínuo (barras 1 e 7) com a viga 2 na mesa.
        var model = ConnectionGeneratorTests.Model();
        var c = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var plate = ConnectionGeometry.Plates(model, c).Single(p => p.Part == 2);
        Assert.Equal(3 + H / 2 + ClassicTemplates.RowFromFlange + ClassicTemplates.EndDistance, Span(plate, p => p.Z).Max, 1e-9);
        Assert.Equal(3 - H / 2 - 0.025, Span(plate, p => p.Z).Min, 1e-9);
        Assert.Equal(0.15, Span(plate, p => p.X).Min, 1e-9); // na face da mesa do pilar (d/2)

        // Quatro linhas de duas colunas; a de cima fica fora da viga.
        var rows = c.Operations.OfType<BoltOperation>().ToList();
        Assert.Equal(4, rows.Count);
        Assert.All(rows, r => Assert.Equal(2, r.Layout.Count));
        Assert.Single(rows, r => r.At.Z > H / 2);

        // Pilar contínuo: o enrijecedor da mesa de baixo na barra de apoio (desce do nó) e o de cima na continuação, com
        // posição negativa (formato 30).
        Assert.Equal(new[] { -(H / 2 - Tf / 2), H / 2 - Tf / 2 }, c.Operations.OfType<StiffenerOperation>().Select(x => x.Position).Order(),
            new Comparison(1e-9));
    }

    private sealed class Comparison(double tolerance) : IEqualityComparer<double>
    {
        public bool Equals(double a, double b) => Math.Abs(a - b) <= tolerance;

        public int GetHashCode(double obj) => 0;
    }

    /// <summary>
    /// Filete que encosta só em parte, pela geometria: a viga soldada gerada na horizontal e depois inclinada (a ponta
    /// gira e só metade da alma e uma mesa ficam na mesa do pilar) sai com a solda não verificada, em vez de passar com
    /// as forças de meio cordão; na horizontal, sem o aviso.
    /// </summary>
    [Fact]
    public void Filete_que_encosta_so_em_parte_na_malha_reprova_como_nao_verificado()
    {
        static StructuralModel Tilted(double dz)
        {
            var model = new StructuralModel();
            var steel = SteelGrades.MR250.ToCoreMaterial();
            Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
            var n1 = model.AddNode(1, 0, 0, 3);
            model.AddMember(new Member(1, model.AddNode(10, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
            model.AddMember(new Member(7, n1, model.AddNode(11, 0, 0, 6), Profile("CS 300 x 62"), steel));
            model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3 + dz), Profile("VS 450 x 51"), steel));
            return model;
        }

        var c = ClassicTemplates.WeldedBeam(Tilted(0), 1, 1, 1, 2);
        var loads = new[] { new MemberLoad(2, new Vector3(0, 0, -50), new Vector3(0, -60, 0)) };
        IReadOnlyList<PartCheck> Checks(StructuralModel m) => ConnectionFem.Check(m, c, ConnectionFem.Analyze(m, c, loads, 0.03));

        Assert.DoesNotContain(Checks(Tilted(0)), x => x.Title.Contains("só em parte"));
        var partial = Assert.Single(Checks(Tilted(0.3)), x => x.Title.Contains("só em parte"));
        Assert.False(partial.Ok);
        Assert.Contains("bordas encostadas", partial.Title);
    }

    [Fact]
    public void Viga_soldada_no_pilar_continuo_tem_solda_de_barra_e_enrijecedores_dos_dois_lados_do_no()
    {
        var model = ConnectionGeneratorTests.Model();
        var c = ClassicTemplates.WeldedBeam(model, 1, 1, 1, 2);
        Assert.All(c.Operations.OfType<WeldOperation>(), w => Assert.Equal(-2, w.Part));
        Assert.Equal(2, c.Operations.OfType<StiffenerOperation>().Count());

        // A viga acaba na face da mesa do pilar (d/2 = 150 mm) e os cordões aparecem na vista 3D.
        var beam = ConnectionGeometry.Members(model, c, 0.6).Single(p => p.Part == -2);
        Assert.Equal(0.15, Span(beam, p => p.X).Min, 1e-9);
        var welds = ConnectionGeometry.Welds(model, c);
        Assert.Contains(welds, w => w.Part == 2);
        Assert.Contains(welds, w => w.Part == 3);

        // Elementos finitos: os dois enrijecedores entram na malha (o de cima na continuação) e a solda liga a viga ao pilar.
        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(2, new Vector3(0, 0, -50), new Vector3(0, -60, 0)) }, 0.06);
        Assert.Contains(r.Parts, p => p.Part == 4);
        Assert.Contains(r.Parts, p => p.Part == 5);
        var checks = ConnectionFem.Check(model, c, r);
        Assert.Contains(checks, x => x.Part == 2);
        Assert.Contains(checks, x => x.Part == 3);

        // Dimensionamento: o filete sobe com o momento até as soldas e os enrijecedores passarem.
        var loads = new[] { new MemberLoad(2, new Vector3(0, 0, -150), new Vector3(0, -225, 0)) };
        var sized = ConnectionSizing.SizeByFem(model, ClassicTemplates.WeldLegs.Select(leg => ClassicTemplates.WeldedBeam(model, 1, 1, 1, 2, leg)), loads, 0.06);
        Assert.True(sized.Operations.OfType<WeldOperation>().First().Weld.Leg > 0.006);
        Assert.All(ConnectionFem.Check(model, sized, ConnectionFem.Analyze(model, sized, loads, 0.06)).Where(x => x.Part > 0), x => Assert.True(x.Ok, x.Title));

        // O gerador usa este modelo na rígida soldada.
        var generated = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Welded: true, Rigid: true));
        Assert.Contains(generated.Connections, x => x is GenericConnection g && g.Operations.OfType<WeldOperation>().Any(w => w.Part == -2));
    }

    [Fact]
    public void Chapa_estendida_que_cruza_barra_do_no_vizinho_vira_viga_soldada()
    {
        // Achado da Revit no galpão IBLab (26/12): a chapa estendida da viga subia pelo banzo da tesoura, 12 cm acima, que
        // não é da ligação. Aqui a escora 9 (CS 300, nó 12 a 0,40 m acima) desce até 3,25 m, e a chapa estendida da VS 450
        // sobe até 3 + 0,225 + linha + borda.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var (n1, n12) = (model.AddNode(1, 0, 0, 3), model.AddNode(12, 0, 0, 3.4));
        model.AddMember(new Member(1, model.AddNode(10, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(7, n1, n12, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(8, n12, model.AddNode(11, 0, 0, 6), Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(9, n12, model.AddNode(13, 6, 0, 3.4), Profile("CS 300 x 62"), steel));
        Assert.True(3 + H / 2 + ClassicTemplates.RowFromFlange + ClassicTemplates.EndDistance > 3.25);

        var plate = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var hit = Assert.Single(ConnectionInterference.Members(model, plate));
        Assert.Equal((2, 9), (hit.Part, hit.Member));
        // O gerador solda a viga direto na mesa (nada acima da mesa de cima dela).
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true)).Connections;
        var welded = Assert.Single(made, x => x.Node == 1 && x.SupportedMember == 2);
        Assert.Equal(nameof(ClassicTemplates.WeldedBeam), ((GenericConnection)welded).Template);
        Assert.Empty(ConnectionInterference.Members(model, welded));
    }

    [Fact]
    public void No_topo_do_pilar_o_pilar_sobe_ate_a_borda_e_ganha_os_dois_enrijecedores()
    {
        var model = Top();
        var c = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var extend = Assert.Single(c.Operations.OfType<ExtendOperation>());
        Assert.Equal(H / 2 + ClassicTemplates.RowFromFlange + ClassicTemplates.EndDistance, extend.Distance, 1e-9);
        // Chapa de topo e as duas mesas da viga.
        Assert.Equal(3, c.Operations.OfType<StiffenerOperation>().Count());
        var column = ConnectionGeometry.Members(model, c, 0.6).Single(p => p.Part == -1);
        Assert.Equal(3 + extend.Distance, Span(column, p => p.Z).Max, 1e-9);
    }

    [Fact]
    public void Dimensionamento_pelos_elementos_finitos_engrossa_com_o_momento()
    {
        var model = Top();
        GenericConnection Make(double t, double d) => ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange, t, d);
        var small = ConnectionSizing.SizeByFem(model, Make, new[] { new MemberLoad(2, new Vector3(0, 0, -20), new Vector3(0, -10, 0)) }, 0.06);
        Assert.Equal(0.016, small.Operations.OfType<PlateOperation>().Single().Thickness, 1e-9);
        Assert.Equal(0.020, small.Operations.OfType<BoltOperation>().First().Layout.Diameter, 1e-9);

        var loads = new[] { new MemberLoad(2, new Vector3(0, 0, -100), new Vector3(0, -120, 0)) };
        var big = ConnectionSizing.SizeByFem(model, Make, loads, 0.06);
        var t = big.Operations.OfType<PlateOperation>().Single().Thickness;
        var d = big.Operations.OfType<BoltOperation>().First().Layout.Diameter;
        Assert.True(t > 0.016 || d > 0.020);
        var failing = ConnectionFem.Check(model, big, ConnectionFem.Analyze(model, big, loads, 0.06)).Where(x => x.Part > 0 && !x.Ok).Select(x => $"{x.Part} {x.Title}: {x.Utilization:0.00}").ToList();
        Assert.True(failing.Count == 0, string.Join("; ", failing));

        // Degraus em paralelo (de 3 em 3 depois do primeiro) dão o mesmo degrau da subida um a um.
        var ladder = ConnectionSizing.PlateRungs.Take(7).Select(r => Make(r.Thickness, r.Diameter)).ToList();
        Assert.Equal(ConnectionSizing.Rung(model, ladder, loads, 0.06), ConnectionSizing.Rung(model, ladder, loads, 0.06, width: 3));
    }

    [Fact]
    public void Cantoneira_de_assento_apoia_a_mesa_de_baixo_e_a_de_topo_segura_a_de_cima()
    {
        var model = ConnectionGeneratorTests.Model();
        var c = ClassicTemplates.SeatedAngle(model, 1, 1, 1, 2);
        var plates = ConnectionGeometry.Plates(model, c).ToDictionary(p => p.Part);
        // Aba deitada do assento logo abaixo da mesa de baixo; a de topo logo acima da mesa de cima.
        Assert.Equal(3 - H / 2, Span(plates[3], p => p.Z).Max, 1e-9);
        Assert.Equal(3 + H / 2, Span(plates[8], p => p.Z).Min, 1e-9);
        // Abas de pé na face da mesa do pilar; a viga afastada da folga.
        Assert.Equal(0.15, Span(plates[2], p => p.X).Min, 1e-9);
        Assert.Equal(0.15 + ClassicTemplates.Gap, Span(ConnectionGeometry.Members(model, c, 0.6).Single(p => p.Part == -2), p => p.X).Min, 1e-9);

        // Elementos finitos com a cortante: a carga desce pelos parafusos da mesa para o assento e dele para o pilar.
        var loads = new[] { new MemberLoad(2, new Vector3(0, 0, -60), Vector3.Zero) };
        var r = ConnectionFem.Analyze(model, c, loads, 0.05);
        Assert.Contains(r.Parts, p => p.Part == 3 && p.Utilization > 0.01);
        var sized = ConnectionSizing.SizeByFem(model, new[] { 0.0095, 0.0125, 0.016, 0.019 }.Select(t => ClassicTemplates.SeatedAngle(model, 1, 1, 1, 2, t)), loads, 0.05);
        Assert.All(ConnectionFem.Check(model, sized, ConnectionFem.Analyze(model, sized, loads, 0.05)).Where(x => x.Part > 0), x => Assert.True(x.Ok, x.Title));
    }

    [Fact]
    public void Viga_baixa_demais_para_chapa_ou_cantoneiras_ganha_assento_no_gerador()
    {
        // I 101,60 × 11,46: na alma livre não cabem duas linhas de parafusos, nem a 50 mm.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var column = new Section("CS 300 x 62", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 300 x 62") };
        var beam = ProfileCatalogs.FindAll("I 101,60 x 11,46").First().ToCoreSection();
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(10, 0, 0, 0), n1, column, steel));
        model.AddMember(new Member(7, n1, model.AddNode(11, 0, 0, 6), column, steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 4, 0, 3), beam, steel) { ConnectionAtStart = EndConnection.Pinned });
        Assert.DoesNotContain(ConnectionLibrary.Options(model, 1, 1, 1, 2, SupportFace.ColumnFlange), o => o.Fits);

        var c = Assert.IsType<GenericConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections));
        Assert.Equal(ClassicTemplates.SeatedAngle(model, c.Id, 1, 1, 2).Operations.Select(o => o.GetType()), c.Operations.Select(o => o.GetType()));
        Assert.Equal(4, c.Operations.OfType<PlateOperation>().Count()); // as duas abas do assento e as duas da cantoneira de topo
        Assert.Empty(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Welded: true)).Connections);
    }

    /// <summary>
    /// Viga articulada no cálculo: a rótula do modelo de barras fica no eixo do pilar, a da ligação na face dele. Com a
    /// resultante tomada no nó, a cortante de 125 kN vezes meia altura do pilar e mais virava momento no tê, e os
    /// parafusos saíam tracionados a 5× (varredura de 26/12). Com o momento liberado nulo na face, a mesma cortante dá
    /// menos da metade do aproveitamento da viga contínua com a mesma carga no nó.
    /// </summary>
    [Fact]
    public void Viga_articulada_nao_poe_momento_no_te_pelos_elementos_finitos()
    {
        double Worst(EndConnection start)
        {
            var model = new StructuralModel();
            var steel = SteelGrades.MR250.ToCoreMaterial();
            Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
            var n1 = model.AddNode(1, 0, 0, 3);
            model.AddMember(new Member(1, model.AddNode(10, 0, 0, 0), n1, P("CS 300 x 62"), steel));
            model.AddMember(new Member(7, n1, model.AddNode(11, 0, 0, 6), P("CS 300 x 62"), steel));
            model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), P("VS 450 x 51"), steel) { ConnectionAtStart = start });
            var c = ClassicTemplates.Tee(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
            var r = ConnectionFem.Analyze(model, c, [new MemberLoad(2, new Vector3(0, 0, -125), new Vector3(0, 0, 0))], 0.05);
            return ConnectionFem.Check(model, c, r).Max(x => x.Utilization);
        }

        var (pinned, rigid) = (Worst(EndConnection.Pinned), Worst(EndConnection.Rigid));
        Assert.True(pinned < rigid / 2, $"{pinned:F2} contra {rigid:F2}");
    }

    [Fact]
    public void Te_parafusado_no_pilar_e_na_alma_da_viga()
    {
        var model = ConnectionGeneratorTests.Model();
        var c = ClassicTemplates.Tee(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var plates = ConnectionGeometry.Plates(model, c).ToDictionary(p => p.Part);
        Assert.Equal(0.15, Span(plates[2], p => p.X).Min, 1e-9);
        Assert.Equal(0.0063 / 2, Span(plates[3], p => p.Y).Min, 1e-9); // encostada na alma da VS 450 × 51 (t_w = 6,3 mm)

        // A mesa do tê presa no pilar deixa a ponta quase engastada: o momento V·e vai para os parafusos da alma, e o
        // dimensionamento engrossa o tê e os parafusos até passar.
        var loads = new[] { new MemberLoad(2, new Vector3(0, 0, -60), Vector3.Zero) };
        var start = ConnectionFem.Check(model, c, ConnectionFem.Analyze(model, c, loads, 0.05));
        Assert.Contains(start, x => x.Part == 5); // parafusos no pilar
        Assert.Contains(start, x => x.Part == 6); // parafusos na alma
        var ladder = new[] { 0.020, 0.022, 0.024, 0.027 }.SelectMany(d => new[] { 0.0095, 0.0125, 0.016, 0.019 }
            .Select(t => ClassicTemplates.Tee(model, 1, 1, 1, 2, SupportFace.ColumnFlange, t, d)));
        var sized = ConnectionSizing.SizeByFem(model, ladder, loads, 0.05);
        Assert.All(ConnectionFem.Check(model, sized, ConnectionFem.Analyze(model, sized, loads, 0.05)).Where(x => x.Part > 0), x => Assert.True(x.Ok, x.Title));
    }

    [Fact]
    public void Biblioteca_classica_na_mesa_do_pilar_continuo_tem_todos_os_tipos()
    {
        var model = ConnectionGeneratorTests.Model();
        Assert.Equal(Enum.GetValues<ClassicKind>().Where(k => k is not (ClassicKind.WebContinuity or ClassicKind.SkewedClipAngle)).Order(), ClassicTemplates.Options(model, 1, 1, 1, 2, SupportFace.ColumnFlange).Select(o => o.Kind).Order());
        Assert.Equal(new[] { ClassicKind.Tee, ClassicKind.WebContinuity }, ClassicTemplates.Options(model, 1, 1, 1, 3, SupportFace.ColumnWeb).Select(o => o.Kind));
    }

    [Theory]
    [InlineData(ClassicKind.MomentFlangePlates)]
    [InlineData(ClassicKind.MomentFlangeTees)]
    [InlineData(ClassicKind.StiffenedSeat)]
    [InlineData(ClassicKind.SeatTee)]
    public void Modelo_classico_leva_a_carga_pelos_parafusos_aos_elementos_finitos(ClassicKind kind)
    {
        var model = ConnectionGeneratorTests.Model();
        var option = ClassicTemplates.Options(model, 1, 1, 1, 2, SupportFace.ColumnFlange).Single(o => o.Kind == kind);
        var c = option.Connection;
        // Rígidas com momento; articuladas só com a cortante.
        var load = new MemberLoad(2, new Vector3(0, 0, -40), option.Rigid ? new Vector3(0, -40, 0) : Vector3.Zero);
        var r = ConnectionFem.Analyze(model, c, new[] { load }, 0.06);

        // Toda chapa entra na malha e todo grupo de parafusos trabalha.
        Assert.All(c.Operations.OfType<PlateOperation>(), p => Assert.Contains(r.Parts, x => x.Part == p.Id));
        var checks = ConnectionFem.Check(model, c, r);
        Assert.All(c.Operations.OfType<BoltOperation>(), b => Assert.Contains(checks, x => x.Part == b.Id && x.Utilization > 0.005));
        // A viga não encosta no pilar: a ponta dela fica na folga.
        Assert.True(ConnectionOperations.Start(model, c, 2) > 0.15);
    }

    [Fact]
    public void Emenda_articulada_de_viga_tem_talas_na_alma_parafusadas_nas_duas_vigas()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var n1 = model.AddNode(1, 3, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 3), n1, section, steel));
        model.AddMember(new Member(2, n1, model.AddNode(3, 6, 0, 3), section, steel));

        // Contínua no cálculo: emenda rígida mesmo com a escolha articulada (as liberações decidem).
        Assert.IsType<SpliceConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), splices: true).Connections));
        model.ReplaceMember(model.GetMember(2).WithConnections(EndConnection.Pinned, EndConnection.Rigid));
        var c = Assert.IsType<GenericConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true), splices: true).Connections));
        Assert.Equal(2, c.Operations.OfType<PlateOperation>().Count());

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(2, new Vector3(0, 0, -60), Vector3.Zero) }, 0.05);
        var checks = ConnectionFem.Check(model, c, r);
        Assert.Contains(checks, x => x.Part == 5 && x.Utilization > 0.01);
        Assert.Contains(checks, x => x.Part == 6 && x.Utilization > 0.01);
        Assert.All(checks.Where(x => x.Part > 0), x => Assert.True(x.Ok, x.Title));
    }

    [Fact]
    public void Emenda_por_chapas_de_topo_leva_momento_pelos_parafusos_entre_as_chapas()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var n1 = model.AddNode(1, 3, 0, 3.3);
        // Viga inclinada (10%), alinhada dos dois lados do nó.
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 3), n1, section, steel));
        model.AddMember(new Member(2, n1, model.AddNode(3, 6, 0, 3.6), section, steel));
        var c = ClassicTemplates.EndPlateSplice(model, 1, 1, 1, 2);
        var plates = ConnectionGeometry.Plates(model, c).ToDictionary(p => p.Part);
        // As chapas se encostam no nó, perpendiculares à viga.
        // Medido ao longo da barra 1 a partir do nó: a chapa dela em [0, t], a da barra 2 em [−t, 0].
        var intoA = new Vector3(-3, 0, -0.3).Normalized();
        double Along(Vector3 p) => Vector3.Dot(p - new Vector3(3, 0, 3.3), intoA);
        Assert.Equal((0.0, 0.019), (Math.Round(Span(plates[3], Along).Min, 9), Math.Round(Span(plates[3], Along).Max, 9)));
        Assert.Equal((-0.019, 0.0), (Math.Round(Span(plates[4], Along).Min, 9), Math.Round(Span(plates[4], Along).Max, 9)));

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(2, new Vector3(0, 0, -30), new Vector3(0, -40, 0)) }, 0.05);
        var checks = ConnectionFem.Check(model, c, r);
        Assert.Contains(checks, x => x.Part == 5 && x.Utilization > 0.01);
        Assert.Contains(r.Parts, p => p.Part == 3);
        Assert.Contains(r.Parts, p => p.Part == 4);
    }

    [Theory]
    [InlineData("travessas soldadas")]
    [InlineData("travessas parafusadas")]
    [InlineData("canto")]
    [InlineData("recortada")]
    public void Variantes_da_placa_de_base_levam_a_carga_ao_concreto(string variant)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("CS 250 x 52", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 250 x 52") };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), section, steel));
        var cb = ConnectionDefaults.ColumnBase(model, 1, 1, 1);
        var c = variant switch
        {
            "travessas soldadas" => ClassicTemplates.BaseWithTraverses(model, cb),
            "travessas parafusadas" => ClassicTemplates.BaseWithTraverses(model, cb, bolted: true),
            "canto" => ClassicTemplates.CornerBase(model, cb),
            _ => ClassicTemplates.CutBase(model, cb),
        };
        var plate = ConnectionGeometry.Plates(model, c).Single(p => p.Part == 1);
        if (variant == "canto")
        {
            // O pilar (b_f = 250 mm, em y) fica a 20 mm da borda de +y da placa.
            Assert.Equal(0.125 + 0.020, Span(plate, p => p.Y).Max, 1e-9);
        }

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(1, new Vector3(0, 0, -300), new Vector3(0, 20, 0)) }, 0.05);
        Assert.All(c.Operations.OfType<PlateOperation>(), p => Assert.Contains(r.Parts, x => x.Part == p.Id));
        Assert.Contains(ConnectionFem.Check(model, c, r), x => x.Part == 2); // chumbadores
    }

    internal static StructuralModel Portal()
    {
        // Pilar CS 300 × 62 até 6 m e duas vigas VS 450 × 51 a 10% até a cumeeira em x = 10 m.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var knee = model.AddNode(1, 0, 0, 6);
        var ridge = model.AddNode(2, 10, 0, 7);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), knee, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, knee, ridge, Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(3, ridge, model.AddNode(4, 20, 0, 6), Profile("VS 450 x 51"), steel));
        return model;
    }

    [Fact]
    public void Mesa_comprimida_do_joelho_usa_a_secao_com_a_misula()
    {
        // SCI P398 (2013), passo 2: na viga com mísula, F_c,fb,Rd = M_c,Rd/(h_b − t_fb) com M_c,Rd e h_b da seção com a mísula
        // (sem a mesa intermediária). Com o M_c,Rd da VS 450 × 51 sem mísula sobre a altura da mísula, o joelho com momento
        // invertido parava abaixo do momento da viga em toda a escada (estudo do galpão de 12 × 18 m, 26/12).
        var model = Portal();
        var j = EndPlateMomentDesign.From(model, ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2), topTension: false);
        var (bf, tw, fy) = (0.200, 0.0063, 250e3);
        Assert.True(j.Depth > 2 * H - 0.01); // mísula de uma altura da viga
        var zx = bf * Tf * (j.Depth - Tf) + tw * (j.Depth - 2 * Tf) * (j.Depth - 2 * Tf) / 4;
        Assert.Equal(zx * fy / 1.10, j.BeamMoment, 1e-6);
        var plain = (bf * Tf * (H - Tf) + tw * (H - 2 * Tf) * (H - 2 * Tf) / 4) * fy / 1.10;
        Assert.True(j.BeamMoment / (j.Depth - Tf) > plain / (H - Tf)); // a mesa resiste mais que na viga sem mísula
    }

    [Fact]
    public void Trecho_da_viga_vai_uma_altura_alem_da_ponta_da_misula()
    {
        // Com o trecho acabando na ponta da mísula (2·d), a carga entra em cima das soldas dela e elas saem quase o triplo
        // (242 contra 85 kN/m; achado da ponte OpenSees). Passando uma altura além, 2 ou 3 alturas dão as mesmas soldas.
        var model = Portal();
        var c = ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2);
        var loads = new[] { new MemberLoad(2, new Vector3(0, 0, -50), new Vector3(0, 30, 0)) };
        IReadOnlyDictionary<int, double> Welds(double depths)
        {
            var r = ConnectionFem.Analyze(model, c, loads, 0.05, depths);
            var ids = c.Operations.OfType<WeldOperation>().Select(w => w.Id).ToHashSet();
            return ConnectionFem.Check(model, c, r).Where(x => ids.Contains(x.Part)).GroupBy(x => x.Part).ToDictionary(g => g.Key, g => g.Max(x => x.Utilization));
        }

        var (two, three) = (Welds(2), Welds(3));
        Assert.NotEmpty(two);
        // Só as soldas que trabalham: com a alma e a mesa da mísula mais grossas (22/12), as delas ficam abaixo de 6% e a
        // razão entre números tão pequenos não diz nada.
        Assert.All(two.Where(w => three[w.Key] > 0.1), w => Assert.InRange(w.Value / three[w.Key], 0.9, 1.1));
    }

    [Fact]
    public void Soldas_da_alma_e_da_ponta_da_misula_levam_a_perna_maxima_da_borda()
    {
        // NBR 8800, 6.2.6.2: borda de espessura t ≥ 6,3 mm aceita perna até t − 1,5 mm. Chapa de 31,5 mm: alma e mesa
        // da mísula de 16 mm (metade da chapa, para cima na série), perna de 14 mm (14,5 em mm inteiro), acima dos 12 mm de sempre da chapa.
        var model = Portal();
        var c = ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2, 0.0315, 0.027);
        var welds = c.Operations.OfType<WeldOperation>().ToDictionary(w => w.Id);
        Assert.Equal(0.014, welds[7].Weld.Leg, 9);
        Assert.Equal(0.014, welds[11].Weld.Leg, 9);
    }

    [Fact]
    public void Joelho_com_misula_tem_a_chapa_na_mesa_do_pilar_e_a_misula_embaixo_da_viga()
    {
        var model = Portal();
        var c = ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2);
        var plates = ConnectionGeometry.Plates(model, c).ToDictionary(p => p.Part);
        var end = plates[c.Operations.OfType<PlateOperation>().First().Id];
        // Chapa de 25 mm encostada na mesa do pilar (d/2 = 150 mm), na vertical, do topo da viga ao pé da mísula.
        Assert.Equal((0.15, 0.175), (Math.Round(Span(end, p => p.X).Min, 6), Math.Round(Span(end, p => p.X).Max, 6)));
        Assert.True(Span(end, p => p.Z).Max > 6 + 0.015 + H / 2 / Math.Cos(Math.Atan(0.1)));
        Assert.True(Span(end, p => p.Z).Min < 6 - H / 2 - H);
        // Pilar no topo: sobe até a borda da chapa e fecha com chapa de topo (que faz as vezes do enrijecedor da mesa de
        // cima, a 30 mm dela) e ganha o enrijecedor na mesa da mísula.
        Assert.Equal(Span(end, p => p.Z).Max, Span(ConnectionGeometry.Members(model, c, 0.6).Single(p => p.Part == -1), p => p.Z).Max, 1e-6);
        Assert.Equal(2, c.Operations.OfType<StiffenerOperation>().Count());
        // Parafusos acima e abaixo da mesa de baixo da viga, que continua dentro da mísula (a arruela não bate na solda).
        Assert.Equal(2, c.Operations.OfType<BoltOperation>().Count());

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(2, new Vector3(0, 0, -60), new Vector3(0, 150, 0)) }, 0.06);
        Assert.All(c.Operations.OfType<PlateOperation>(), p => Assert.Contains(r.Parts, x => x.Part == p.Id));
        var bolts = c.Operations.OfType<BoltOperation>().Select(b => b.Id).ToHashSet();
        Assert.Contains(ConnectionFem.Check(model, c, r), x => bolts.Contains(x.Part) && x.Utilization > 0.01);
        Assert.NotEmpty(ConnectionGeometry.Welds(model, c));
    }

    [Fact]
    public void Cumeeira_com_misulas_tem_as_chapas_verticais_encostadas_no_no()
    {
        var model = Portal();
        var c = ClassicTemplates.ApexHaunch(model, 1, 2, 2, 3);
        var ends = c.Operations.OfType<PlateOperation>().Where(p => p.At.Plane == PartPlane.YZ).Select(p => ConnectionGeometry.Plates(model, c).Single(x => x.Part == p.Id)).ToList();
        Assert.Equal(2, ends.Count);
        var spans = ends.Select(e => (Math.Round(Span(e, p => p.X).Min, 6), Math.Round(Span(e, p => p.X).Max, 6))).Order().ToList();
        Assert.Equal(new[] { (9.98, 10.0), (10.0, 10.02) }, spans);

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(3, new Vector3(0, 0, -40), new Vector3(0, -60, 0)) }, 0.06);
        Assert.All(c.Operations.OfType<PlateOperation>(), p => Assert.Contains(r.Parts, x => x.Part == p.Id));
        var bolts = c.Operations.OfType<BoltOperation>().Select(b => b.Id).ToHashSet();
        Assert.Contains(ConnectionFem.Check(model, c, r), x => bolts.Contains(x.Part) && x.Utilization > 0.01);
    }

    [Fact]
    public void Cumeeira_de_chapa_fina_solda_a_mesa_de_cima_na_malha()
    {
        // Achado da ponte OpenSees (22/12): chapa de 12,5 mm e viga a 10%, malha de 25 mm. A fileira de nós da mesa de cima
        // mais perto da chapa ficava a 15,7 mm do plano médio dela, além da tolerância de 13,5 mm, e a mesa ficava sem solda.
        var model = Portal();
        var c = ClassicTemplates.ApexHaunch(model, 1, 2, 2, 3, thickness: 0.0125);
        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(3, new Vector3(0, 0, -40), new Vector3(0, -60, 0)) }, 0.025);
        // Solda chapa–mesas de cada lado (op. 5 na viga 2 e op. 16 na viga 3): elos junto à mesa de cima (z ≈ 7 + 0,225 m).
        foreach (var op in new[] { 5, 16 })
        {
            Assert.Contains(r.WeldLinks, w => w.Operation == op && w.Point.Z > 7.17);
        }
    }

    [Fact]
    public void Solda_que_nao_encosta_nas_pecas_reprova_como_nao_verificada()
    {
        // Alma da mísula (op. 2) "soldada" no pilar: a chapa de extremidade fica entre as duas, então nenhum nó encosta.
        var model = Portal();
        var knee = ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2);
        var c = knee.With(new WeldOperation(99, 2, 1, true, new FilletWeld(0.006, 0.2, 485e3)));
        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(2, new Vector3(0, 0, -20), new Vector3(0, 30, 0)) }, 0.06);
        Assert.DoesNotContain(r.WeldLinks, w => w.Operation == 99);
        var check = Assert.Single(ConnectionFem.Check(model, c, r), x => x.Part == 99);
        Assert.False(check.Ok);
        Assert.Contains("não verificada", check.Title);
    }

    [Fact]
    public void Gerador_rigido_no_portico_poe_joelhos_com_misula_e_cumeeira()
    {
        var model = Portal();
        model.AddMember(new Member(4, model.AddNode(5, 20, 0, 0), model.GetNode(4), model.GetMember(1).Section, model.GetMember(1).Material));
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true));
        // Dois joelhos (vigas inclinadas no topo dos pilares) e a cumeeira.
        Assert.Equal(3, made.Connections.Count);
        Assert.Contains(made.Connections, c => c.Node == 2 && c is GenericConnection g && g.Operations.OfType<PlateOperation>().Count(p => p.At.Plane == PartPlane.YZ) == 2);
        Assert.All(made.Connections.Where(c => c.Node != 2), c => Assert.Contains(((GenericConnection)c).Operations, o => o is PlateOperation { At.Plane: PartPlane.XZ }));
        // As pontas contínuas decidem: a escolha articulada dá o mesmo pórtico rígido.
        Assert.Equal(made.Connections.Select(c => c.GetType()), ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections.Select(c => c.GetType()));
        // Vigas rotuladas nos joelhos e na cumeeira: articuladas, sem cumeeira, mesmo com a escolha rígida.
        model.ReplaceMember(model.GetMember(2).WithConnections(EndConnection.Pinned, EndConnection.Pinned));
        model.ReplaceMember(model.GetMember(3).WithConnections(EndConnection.Pinned, EndConnection.Pinned));
        var pinned = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true)).Connections;
        Assert.Equal(2, pinned.Count);
        Assert.DoesNotContain(pinned, c => c.Node == 2);
        Assert.Empty(ConnectionGenerator.Mismatches(model, pinned));
    }

    [Fact]
    public void Pilar_continuo_com_viga_rigida_nas_duas_mesas_tem_um_jogo_de_enrijecedores_so()
    {
        // Antes as duas chapas estendidas punham os mesmos enrijecedores no pilar e eles se cruzavam (10,8 mm).
        var model = Top();
        var column = model.GetMember(1);
        var beam = model.GetMember(2);
        model.AddMember(new Member(4, model.GetNode(1), model.AddNode(5, 0, 0, 6), column.Section, column.Material));
        model.AddMember(new Member(3, model.AddNode(4, -6, 0, 3), model.GetNode(1), beam.Section, beam.Material));
        model.Connections = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections;
        Assert.Equal(2, model.Connections.Count);
        Assert.All(model.Connections, c => Assert.Equal(nameof(ClassicTemplates.ExtendedEndPlate), ((GenericConnection)c).Template));
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.NotEmpty(((GenericConnection)model.Connections[0]).Operations.OfType<StiffenerOperation>());
        Assert.Empty(((GenericConnection)model.Connections[1]).Operations.OfType<StiffenerOperation>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Topo_do_pilar_com_viga_nas_duas_mesas_tem_uma_chapa_de_topo_so(bool continuous)
    {
        // Pilar de cobertura com viga dos dois lados: as duas ligações prolongam o pilar, a chapa de topo é só da primeira.
        var model = Top();
        var beam = model.GetMember(2);
        var other = new Member(3, model.AddNode(4, -6, 0, 3), model.GetNode(1), beam.Section, beam.Material);
        model.AddMember(continuous ? other : other.WithConnections(EndConnection.Rigid, EndConnection.Pinned));
        if (!continuous)
        {
            model.ReplaceMember(beam.WithConnections(EndConnection.Pinned, EndConnection.Rigid));
        }

        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections;
        Assert.Equal(2, made.Count);
        var all = made.Select(c => c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c)).ToList();
        Assert.All(all, g => Assert.Contains(g.Operations, o => o is ExtendOperation { Member: 1 }));
        Assert.Single(all.SelectMany(g => g.Operations.OfType<StiffenerOperation>().Where(st => st.Member == 1 && Math.Abs(st.Position - st.Thickness / 2) < 1e-9)));
    }

    [Fact]
    public void Ligacoes_que_contradizem_as_pontas_das_barras_sao_listadas()
    {
        var model = Portal();
        model.AddMember(new Member(4, model.AddNode(5, 20, 0, 0), model.GetNode(4), model.GetMember(1).Section, model.GetMember(1).Material));

        // Pórtico contínuo gerado (o gerador segue as pontas): nada contradiz.
        Assert.Empty(ConnectionGenerator.Mismatches(model, ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections));

        // Ligações geradas com as vigas rotuladas e depois as vigas voltam a ser contínuas: as dos joelhos ficam
        // articuladas e a cumeeira sem ligação.
        var hinged = Portal();
        hinged.AddMember(new Member(4, hinged.AddNode(5, 20, 0, 0), hinged.GetNode(4), hinged.GetMember(1).Section, hinged.GetMember(1).Material));
        hinged.ReplaceMember(hinged.GetMember(2).WithConnections(EndConnection.Pinned, EndConnection.Pinned));
        hinged.ReplaceMember(hinged.GetMember(3).WithConnections(EndConnection.Pinned, EndConnection.Pinned));
        var pinned = ConnectionGenerator.Mismatches(model, ConnectionGenerator.GeneratePreferred(hinged, new ConnectionPreference()).Connections);
        Assert.Equal(new[] { (1, 2), (4, 3) }, pinned.Where(x => x.Kind == ConnectionMismatchKind.PinnedOnContinuousEnd).Select(x => (x.Node, x.Member)).Order());
        Assert.Equal(new[] { 2, 3 }, pinned.Where(x => x.Kind == ConnectionMismatchKind.ContinuousWithoutConnection && x.Node == 2).Select(x => x.Member).Order());

        // Viga liberada no joelho com ligação rígida.
        var released = new Member(2, model.GetNode(1), model.GetNode(2), model.GetMember(2).Section, model.GetMember(2).Material) { ConnectionAtStart = EndConnection.Pinned };
        model.ReplaceMember(released);
        var knee = ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2);
        Assert.Equal(ConnectionMismatchKind.RigidOnReleasedEnd, Assert.Single(ConnectionGenerator.Mismatches(model, [knee]), x => x.Connection == 1).Kind);
    }

    /// <summary>
    /// Pilar trocado de W 200 para W 250 depois do joelho gerado: a chapa fica 2 cm dentro do pilar novo. A verificação diz para
    /// gerar de novo, em vez de cair com barra de comprimento nulo na malha.
    /// </summary>
    [Fact]
    public void Joelho_com_o_pilar_trocado_pede_para_gerar_de_novo()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        Section Rolled(string d) => ProfileCatalogs.FindAll(d).First(p => p.Designation == d).ToCoreSection();
        var (foot, eave) = (model.AddNode(2, 0, 0, 0), model.AddNode(1, 0, 0, 5));
        model.AddMember(new Member(1, foot, eave, Rolled("W 200 x 22,5"), steel));
        model.AddMember(new Member(2, eave, model.AddNode(3, 6, 0, 5.9), Rolled("W 250 x 17,9"), steel));
        var c = ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2, 0.016, 0.020);
        var load = new[] { new MemberLoad(2, new Vector3(0, 0, -20), new Vector3(0, 30, 0)) };
        Assert.NotEmpty(ConnectionFem.Check(model, c, ConnectionFem.Analyze(model, c, load, 0.05)));
        model.ReplaceMember(new Member(1, foot, eave, Rolled("W 250 x 25,3"), steel));
        Assert.Contains("gere a ligação de novo", Assert.Throws<ArgumentException>(() => ConnectionFem.Analyze(model, c, load, 0.05)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Joelho_na_alma_cabe_entre_as_mesas_do_pilar()
    {
        var model = Portal();
        // Viga a 10% chegando pela alma do pilar (eixo y global).
        model.AddMember(new Member(4, model.GetNode(1), model.AddNode(5, 0, 8, 6.8), model.GetMember(2).Section, model.GetMember(2).Material));
        var c = ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 4, face: SupportFace.ColumnWeb);
        Assert.Equal(SupportFace.ColumnWeb, c.Face);
        var end = ConnectionGeometry.Plates(model, c).Single(p => p.Part == c.Operations.OfType<PlateOperation>().First().Id);
        // Na alma: a chapa fica do lado +y e cabe entre as mesas (d − 2·t_f − 10 mm, CS 300 × 62 com t_f = 16 mm).
        Assert.True(Span(end, p => p.Y).Min > 0 && Span(end, p => p.Y).Max < 0.15);
        Assert.True(Span(end, p => p.X).Max - Span(end, p => p.X).Min <= 0.300 - 2 * 0.016 - 0.010 + 1e-9);

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(4, new Vector3(0, 0, -40), new Vector3(-80, 0, 0)) }, 0.06);
        var bolts = c.Operations.OfType<BoltOperation>().Select(b => b.Id).ToHashSet();
        Assert.Contains(ConnectionFem.Check(model, c, r), x => bolts.Contains(x.Part) && x.Utilization > 0.01);
    }

    /// <summary>Viga quebrada: VS 450 × 51 reta até x = 5 m e depois subindo a 20%.</summary>
    internal static StructuralModel Cranked()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var knee = model.AddNode(1, 5, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 3), knee, section, steel));
        model.AddMember(new Member(2, knee, model.AddNode(3, 10, 0, 4), section, steel));
        return model;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Viga_quebrada_tem_a_junta_no_bissetor(bool welded)
    {
        var model = Cranked();
        var c = ClassicTemplates.MitredJoint(model, 1, 1, 1, 2, welded);
        var plates = c.Operations.OfType<PlateOperation>().Select(p => ConnectionGeometry.Plates(model, c).Single(x => x.Part == p.Id)).ToList();
        Assert.Equal(welded ? 1 : 2, plates.Count);
        // Bissetor de 0° e atan(0,2): o plano sobe para trás: em cima as chapas passam para o lado da viga reta (x < 5), embaixo para o outro.
        var all = plates.SelectMany(p => p.Faces.SelectMany(f => f)).ToList();
        Assert.True(all.Where(p => p.Z > 3.2).Min(p => p.X) < 5 && all.Where(p => p.Z < 2.8).Max(p => p.X) > 5);
        Assert.Equal(1, c.Operations.OfType<CutOperation>().Count(o => o.Part != null && o.Member == 2));

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(2, new Vector3(0, 0, -40), new Vector3(0, 60, 0)) }, 0.06);
        Assert.All(c.Operations.OfType<PlateOperation>(), p => Assert.Contains(r.Parts, x => x.Part == p.Id));
        var checks = ConnectionFem.Check(model, c, r);
        Assert.Contains(checks, x => x.Part == (welded ? c.Operations.OfType<WeldOperation>().First().Id : c.Operations.OfType<BoltOperation>().Single().Id) && x.Utilization > 0.01);
    }

    [Fact]
    public void Gerador_rigido_na_viga_quebrada_poe_a_junta_no_bissetor()
    {
        var model = Cranked();
        var welded = Assert.IsType<GenericConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(true, true)).Connections));
        Assert.Single(welded.Operations.OfType<PlateOperation>());
        var bolted = Assert.IsType<GenericConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true)).Connections));
        Assert.Equal(2, bolted.Operations.OfType<PlateOperation>().Count());
    }

    /// <summary>Viga principal VS 450 × 51 no eixo y; duas VS 300 × 23 chegando pelos dois lados da alma (eixo x).</summary>
    internal static StructuralModel TwoSidesModel() => TwoSides();

    private static StructuralModel TwoSides()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var node = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, -3, 3), node, Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(2, model.AddNode(3, 0, 3, 3), node, Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(3, model.AddNode(4, -5, 0, 3), node, Profile("VS 300 x 23"), steel));
        model.AddMember(new Member(4, model.AddNode(5, 5, 0, 3), node, Profile("VS 300 x 23"), steel));
        return model;
    }

    [Fact]
    public void Chapas_dos_dois_lados_da_alma_dividem_os_parafusos()
    {
        var model = TwoSides();
        var c = ClassicTemplates.DoubleSidedEndPlate(model, 1, 1, 1, 3, 4);
        Assert.Equal(new[] { 4 }, c.OtherMembers);

        // A viga adicional aparece na vista, cortada rente à chapa dela (t_w/2 = 3,15 mm da alma + chapa; VS 450 × 51 com t_w = 6,3 mm).
        var members = ConnectionGeometry.Members(model, c).ToDictionary(p => p.Part);
        var t = c.Operations.OfType<PlateOperation>().First().Thickness;
        Assert.Equal(0.00315 + t, Span(members[-4], p => p.X).Min, 1e-6);
        Assert.Equal(-0.00315 - t, Span(members[-3], p => p.X).Max, 1e-6);

        // As duas vigas carregadas para baixo.
        var down = new Vector3(0, 0, -50);
        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(3, down, Vector3.Zero), new MemberLoad(4, down, Vector3.Zero) }, 0.05);
        Assert.Contains(r.Parts, x => x.Part == c.Operations.OfType<PlateOperation>().Last().Id);
        var bolts = Assert.Single(c.Operations.OfType<BoltOperation>());
        double Bolts(ConnectionFemResult x) => ConnectionFem.Check(model, c, x).Where(y => y.Part == bolts.Id).Max(y => y.Utilization);
        // Só a viga adicional carregada: a carga chega aos parafusos pela chapa dela. Cada plano de corte leva a reação de
        // uma viga, então o aproveitamento quase não muda com as duas (a alma é que leva as duas no esmagamento).
        var b = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(4, down, Vector3.Zero) }, 0.05);
        Assert.True(Bolts(b) > 0.01);
        Assert.InRange(Bolts(r) / Bolts(b), 0.8, 1.5);
    }

    [Fact]
    public void Cantoneiras_dos_dois_lados_da_alma_dividem_os_parafusos()
    {
        var model = TwoSides();
        var c = ClassicTemplates.DoubleSidedClipAngles(model, 1, 1, 1, 3, 4);
        // Dois grupos na alma da viga principal (um por cantoneira), cada um com aba da A, alma e aba da B; um em cada viga.
        var bolts = c.Operations.OfType<BoltOperation>().ToList();
        Assert.Equal(2, bolts.Count(b => b.Parts.Contains(-1) && b.Parts.Count == 3));
        Assert.Single(bolts, b => b.Parts.Contains(-3));
        Assert.Single(bolts, b => b.Parts.Contains(-4));
        Assert.Contains(ConnectionGeometry.Members(model, c), p => p.Part == -4);

        var down = new Vector3(0, 0, -40);
        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(3, down, Vector3.Zero), new MemberLoad(4, down, Vector3.Zero) }, 0.05);
        var checks = ConnectionFem.Check(model, c, r);
        Assert.All(bolts, b => Assert.Contains(checks, x => x.Part == b.Id && x.Utilization > 0.01));
    }

    [Fact]
    public void Cantoneiras_duplas_rodam_nos_elementos_finitos_com_as_abas_unidas()
    {
        var model = TwoSides();
        var c = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 3, SupportFace.ColumnWeb));
        Assert.Equal(2, c.Operations.OfType<ContactOperation>().Count(x => x.Kind == ContactKind.Welded));
        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(3, new Vector3(0, 0, -40), Vector3.Zero) }, 0.05);
        Assert.All(c.Operations.OfType<BoltOperation>(), b => Assert.Contains(ConnectionFem.Check(model, c, r), x => x.Part == b.Id && x.Utilization > 0.01));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Chapa_passante_atravessa_a_alma_e_liga_as_duas_vigas(bool moment)
    {
        var model = TwoSides();
        var c = moment ? ClassicTemplates.MomentBeamToBeam(model, 1, 1, 1, 3, 4) : ClassicTemplates.ThroughPlate(model, 1, 1, 1, 3, 4);
        var plates = c.Operations.OfType<PlateOperation>().Select(p => ConnectionGeometry.Plates(model, c).Single(x => x.Part == p.Id)).ToList();
        Assert.Equal(moment ? 6 : 2, plates.Count);
        // As metades começam nas faces da alma da principal (t_w/2 = 3,15 mm) e saem uma para cada lado; as da alma do mesmo lado em y.
        Assert.Equal(plates.Count / 2, plates.Count(p => Math.Abs(Span(p, q => q.X).Min - 0.00315) < 1e-9));
        Assert.Equal(plates.Count / 2, plates.Count(p => Math.Abs(Span(p, q => q.X).Max + 0.00315) < 1e-9));
        // Rasgos na alma da principal: um para a chapa da alma e, na rígida, um em cada mesa.
        Assert.Equal(moment ? 3 : 1, c.Operations.OfType<HoleOperation>().Count(h => h.Part == -1 && h.Width > 0 && h.Height > 0));
        Assert.Equal(moment ? nameof(ClassicTemplates.MomentBeamToBeam) : nameof(ClassicTemplates.ThroughPlate), c.Template);
        var webs = plates.Take(1).Concat(plates.Skip(moment ? 3 : 1).Take(1)).ToList();
        Assert.Equal(Span(webs[0], q => q.Y).Min, Span(webs[1], q => q.Y).Min, 1e-9);
        Assert.Equal(Span(webs[0], q => q.Y).Max, Span(webs[1], q => q.Y).Max, 1e-9);

        // Carga só na viga A: chega à principal pelas soldas; com momento, as chapas das mesas levam o binário para a B.
        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(3, new Vector3(0, 0, -40), moment ? new Vector3(0, 30, 0) : Vector3.Zero) }, 0.05);
        var checks = ConnectionFem.Check(model, c, r);
        Assert.All(c.Operations.OfType<BoltOperation>().Where(b => b.Parts.Contains(-3)), b => Assert.Contains(checks, x => x.Part == b.Id && x.Utilization > 0.01));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Cantoneira_dobrada_liga_viga_obliqua_a_30_graus_na_alma(int side)
    {
        var model = TwoSides();
        // Viga VS 300 × 23 chegando pelo lado −x da alma, a 30° da normal em planta.
        model.AddMember(new Member(5, model.AddNode(6, -5 * Math.Cos(Math.PI / 6), side * 5 * Math.Sin(Math.PI / 6), 3), model.GetNode(1),
            model.GetMember(3).Section, model.GetMember(3).Material));
        var c = ClassicTemplates.SkewedClipAngle(model, 1, 1, 1, 5);
        Assert.Equal(nameof(ClassicTemplates.SkewedClipAngle), c.Template);
        var plates = c.Operations.OfType<PlateOperation>().Select(p => ConnectionGeometry.Plates(model, c).Single(x => x.Part == p.Id)).ToList();
        // A aba no apoio fica encostada na face −x da alma (t_w/2 = 3,15 mm), e a viga cortada não entra na alma.
        Assert.Equal(-0.00315, Span(plates[1], q => q.X).Max, 6);
        Assert.True(Span(ConnectionGeometry.Members(model, c).Single(x => x.Part == -5), q => q.X).Max < -0.00315);
        // As abas se encontram no canto: a distância entre as duas chapas é zero (até a espessura).
        var gap = plates[0].Faces.SelectMany(f => f).Min(p => plates[1].Faces.SelectMany(f => f).Min(q => (p - q).Length));
        Assert.True(gap < 0.009);

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(5, new Vector3(0, 0, -30), Vector3.Zero) }, 0.04);
        var checks = ConnectionFem.Check(model, c, r);
        Assert.All(c.Operations.OfType<BoltOperation>(), b => Assert.Contains(checks, x => x.Part == b.Id && x.Utilization > 0.01));
    }

    [Fact]
    public void Banzo_de_escada_na_alma_tem_chapa_vertical_e_recorte_na_mesa()
    {
        var model = TwoSides();
        // Banzo VS 300 × 23 subindo a 35° pelo lado −x da alma da VS 450 × 51.
        var rise = Math.Tan(35 * Math.PI / 180);
        model.AddMember(new Member(5, model.AddNode(6, -3, 0, 3 + 3 * rise), model.GetNode(1), model.GetMember(3).Section, model.GetMember(3).Material));
        var c = ClassicTemplates.StairEndPlate(model, 1, 1, 1, 5);
        Assert.Equal(nameof(ClassicTemplates.StairEndPlate), c.Template);
        var plate = ConnectionGeometry.Plates(model, c).Single(p => p.Part == 1);
        var t = c.Operations.OfType<PlateOperation>().Single().Thickness;
        // Chapa vertical encostada na face −x da alma (t_w/2 = 3,15 mm), com a altura do banzo cortado na vertical.
        Assert.Equal((-0.00315 - t, -0.00315), (Math.Round(Span(plate, q => q.X).Min, 6), Math.Round(Span(plate, q => q.X).Max, 6)));
        Assert.True(Span(plate, q => q.Z).Max - Span(plate, q => q.Z).Min > 0.3 * 0.75 / Math.Cos(35 * Math.PI / 180));
        // O banzo sobe se afastando da viga: a face de cima passa pela mesa de cima dentro de b_f/2 e é recortada; a de
        // baixo fica acima da mesa de baixo.
        Assert.Equal(new[] { true }, c.Operations.OfType<CopeOperation>().Where(o => o.Member == 5).Select(o => o.Top));

        // O gerador põe a mesma ligação no banzo (e nada a mais, porque as vigas horizontais não têm apoio).
        var made = Assert.IsType<GenericConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections, x => x.SupportedMember == 5));
        Assert.Equal(nameof(ClassicTemplates.StairEndPlate), made.Template);

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(5, new Vector3(0, 0, -30), Vector3.Zero) }, 0.04);
        var bolts = c.Operations.OfType<BoltOperation>().Select(b => b.Id).ToHashSet();
        Assert.Contains(ConnectionFem.Check(model, c, r), x => bolts.Contains(x.Part) && x.Utilization > 0.01);
    }

    [Fact]
    public void Banzo_de_escada_na_alma_por_cantoneira_tem_aba_em_paralelogramo()
    {
        var model = TwoSides();
        // Banzo VS 300 × 23 subindo a 35° pelo lado −x da alma da VS 450 × 51 (mesmo caso da chapa de extremidade).
        var rise = Math.Tan(35 * Math.PI / 180);
        model.AddMember(new Member(5, model.AddNode(6, -3, 0, 3 + 3 * rise), model.GetNode(1), model.GetMember(3).Section, model.GetMember(3).Material));
        var c = ClassicTemplates.StairClipAngle(model, 1, 1, 1, 5);
        Assert.Equal(nameof(ClassicTemplates.StairClipAngle), c.Template);
        var t = c.Operations.OfType<PlateOperation>().First().Thickness;
        var plates = ConnectionGeometry.Plates(model, c);
        // Aba na viga encostada na face −x da alma (t_w/2 = 3,15 mm).
        var onGirder = plates.Single(p => p.Part == 3);
        Assert.Equal(-0.00315 - t, Span(onGirder, q => q.X).Min, 1e-9);
        Assert.Equal(-0.00315, Span(onGirder, q => q.X).Max, 1e-9);
        // Aba no banzo: começa na face de fora da aba da viga, espessura t em y, e sobe com o banzo (paralelogramo).
        var onStringer = plates.Single(p => p.Part == 2);
        var (x0, x1) = Span(onStringer, q => q.X);
        Assert.Equal(-0.00315 - t, x1, 1e-9);
        Assert.Equal(t, Span(onStringer, q => q.Y).Max - Span(onStringer, q => q.Y).Min, 1e-9);
        double Top(double x) => onStringer.Faces.SelectMany(f => f).Where(q => Math.Abs(q.X - x) < 1e-9).Max(q => q.Z);
        Assert.Equal((x1 - x0) * rise, Top(x0) - Top(x1), 1e-9);

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(5, new Vector3(0, 0, -30), Vector3.Zero) }, 0.04);
        var checks = ConnectionFem.Check(model, c, r);
        foreach (var bolts in c.Operations.OfType<BoltOperation>())
        {
            Assert.Contains(checks, x => x.Part == bolts.Id && x.Utilization > 0.01);
        }
    }

    [Fact]
    public void Chapa_de_plataforma_ajustada_entre_as_mesas_sai_alem_da_ponta()
    {
        var model = TwoSides();
        var c = ClassicTemplates.PlatformPlate(model, 1, 1, 1, 3);
        Assert.Equal(nameof(ClassicTemplates.PlatformPlate), c.Template);
        var plate = ConnectionGeometry.Plates(model, c).Single(p => p.Part == 2);
        // VS 450 × 51: d = 450, t_f = 9,5, b_f = 200, t_w = 6,3 mm. Entre as mesas (±215,5 mm) junto da alma, do lado −x
        // até além da ponta da mesa (100 mm + folga + 2 distâncias de borda).
        Assert.Equal(3.2155, Span(plate, q => q.Z).Max, 1e-9);
        Assert.Equal(-0.00315, Span(plate, q => q.X).Max, 1e-9);
        var bolts = c.Operations.OfType<BoltOperation>().Single();
        Assert.Equal(-(0.100 + ClassicTemplates.Gap + 2 * bolts.Layout.EndDistance), Span(plate, q => q.X).Min, 1e-9);
        // A viga secundária é cortada além da mesa, sem recorte.
        Assert.Equal(0.100 + ClassicTemplates.Gap, c.Operations.OfType<CutOperation>().Single().Distance, 1e-9);

        var r = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(3, new Vector3(0, 0, -30), Vector3.Zero) }, 0.04);
        Assert.Contains(ConnectionFem.Check(model, c, r), x => x.Part == bolts.Id && x.Utilization > 0.01);
    }

    /// <summary>
    /// W 200 x 26,6 (d = 207, t_f = 8,4 mm): entre as mesas cabem 190,2 mm, e as quatro linhas deixavam duas a 10 mm uma da
    /// outra. A viga baixa fica com três linhas, todas a pelo menos 75 mm (2,7·d_b com parafuso de 27 mm, NBR 8800, 6.3.9).
    /// </summary>
    [Fact]
    public void Chapa_estendida_em_viga_baixa_nao_encavala_as_linhas()
    {
        var w200 = new Section("W 200 x 26,6", 0.00342, 2.611e-5, 3.3e-6, 7.65e-8) { Profile = new CatalogReference(ProfileCatalogs.Gerdau.Name, "W 200 x 26,6") };
        var model = Top(w200);
        var c = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var rows = c.Operations.OfType<BoltOperation>().Select(b => b.At.Z).Order().ToList();
        Assert.Equal(3, rows.Count);
        Assert.All(rows.Zip(rows.Skip(1), (a, b) => b - a), gap => Assert.True(gap >= 0.075));
    }
}
