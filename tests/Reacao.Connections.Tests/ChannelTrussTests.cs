using Reacao.Catalogs.Profiles;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Treliça leve de U formado a frio (galpão IBLab 10 × 20 m): banzo U 150 × 50 × 4,75 deitado, diagonais U 125 × 50 × 2,25
/// encaixadas entre as abas e soldadas nelas; ponta do banzo soldada no pilar. Contas fechadas pela NBR 14762:2010
/// (10.2.3-a, 9.6.2 e 9.8.3), MR 250 (f_y 250 MPa, f_u 400 MPa).
/// </summary>
public class ChannelTrussTests
{
    // Deitado, como no galpão: alma na horizontal no banzo e atravessada no plano da treliça nas diagonais.
    private static Section Profile(string designation) =>
        ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == designation).ToCoreSection() with { AxisOnLocalY = SectionAxis.Y };

    /// <summary>Nó 1 no banzo (barras 1 e 2), diagonais 3 e 4 a 45°, pilar 5 sob a ponta esquerda do banzo (nó 2).</summary>
    /// <param name="vertical">Com montante 6 no nó 1 (do mesmo perfil das diagonais), que se sobrepõe a elas na borda da aba.</param>
    /// <param name="ridge">Inclinação das duas metades do banzo, que caem do nó 1 (cumeeira).</param>
    internal static StructuralModel Truss(Section? lying = null, double roll = 0, bool vertical = false, double ridge = 0)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var chord = lying ?? Profile("U 150 x 50 x 4,75");
        var web = lying is null ? Profile("U 125 x 50 x 2,25") : ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 125 x 50 x 2,25").ToCoreSection(BendingAxis.Y);
        var o = model.AddNode(1, 0, 0, 0);
        var left = model.AddNode(2, -1, 0, -ridge);
        model.AddMember(new Member(1, left, o, chord, steel) { RollAngle = roll });
        model.AddMember(new Member(2, o, model.AddNode(3, 1, 0, -ridge), chord, steel) { RollAngle = roll });
        model.AddMember(new Member(3, o, model.AddNode(4, -0.5, 0, -0.5), web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(4, o, model.AddNode(5, 0.5, 0, -0.5), web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var column = new Section("CS 300 x 62", 0.0079, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 300 x 62") };
        model.AddMember(new Member(5, model.AddNode(6, -1, 0, -4), left, column, steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        if (vertical)
        {
            model.AddMember(new Member(6, o, model.AddNode(7, 0, 0, -0.5), web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        }

        return model;
    }

    private sealed class Forces(IReadOnlyDictionary<int, (double N, double Vz)> f) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            f.TryGetValue(memberId, out var v) ? [new SectionForces(0, v.N, 0, v.Vz, 0, 0, 0), new SectionForces(1, v.N, 0, v.Vz, 0, 0, 0)]
                : [new SectionForces(0, 0, 0, 0, 0, 0, 0), new SectionForces(1, 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>
    /// Cordão de cada diagonal: borda da aba do banzo a b_f − x̄ = 50 − 11,78 mm do eixo; a 45° o eixo dela fura a borda a
    /// 38,2 mm do nó e cobre b_f/sen 45° = 70,7 mm, sem encostar na outra. Filete paralelo com L/t ≥ 25:
    /// 0,75·t·L·f_u/2,00 = 23,86 kN por cordão; ruptura nas abas 2·50·2,25·400/1,65 = 54,55 kN; aba do banzo à cortante
    /// 0,6·f_y·40,5·4,75/1,10 = 26,23 kN. Com 30 kN da análise, a força mínima da barra formada a frio (NBR 14762:2010, 10.1-a)
    /// governa: metade de A·f_y/1,10 na diagonal tracionada, que a solda não leva; o filete paralelo à força cresce com a
    /// espessura da barra tanto quanto a resistência dela, então só cordão mais longo resolve.
    /// </summary>
    [Fact]
    public void Diagonais_encaixadas_no_banzo()
    {
        var model = Truss();
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (30, 0), [4] = (-30, 0), [1] = (-130, 5), [2] = (-50, 0) });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections;
        var joint = made.OfType<GenericConnection>().Single(c => c.Template == nameof(BracingTemplates.ChannelJoint));
        Assert.Equal(1, joint.Node);
        var read = BracingTemplates.ReadChannelJoint(model, joint)!.Value;
        Assert.Equal(1, read.Chord.Id);
        Assert.Equal([3, 4], read.Webs.Select(w => w.Brace.Id).Order());
        Assert.All(read.Webs, w => Assert.Equal(0.05 / Math.Sin(Math.PI / 4), w.Web.WeldLength, 4));
        Assert.All(read.Webs, w => Assert.Equal(0.003, w.Web.Leg, 9));

        model.Connections = made;
        var result = ConnectionChecks.Run(model, forces).Single(r => r.Connection == joint);
        Assert.Null(result.Problem);
        var steps = result.Trail!.All().ToList();
        var weld = 0.75 * 0.00225 * (0.05 / Math.Sin(Math.PI / 4)) * 400e3 / 2.00;
        Assert.All(steps.Where(x => x.Title.StartsWith("Filete", StringComparison.Ordinal)), x => Assert.Equal(weld, x.Value, 1));
        var half = 0.5 * model.GetMember(3).Section.Area * 250e3 / 1.10;
        Assert.Equal(half / 2 / weld, steps.Where(x => x.Title.StartsWith("Filete", StringComparison.Ordinal)).Max(x => x.Verdict!.Utilization), 2);
        Assert.Equal(2 * 0.05 * 0.00225 * 400e3 / 1.65, Assert.Single(steps, x => x.Title.StartsWith("Barra à tração", StringComparison.Ordinal)).Value, 3);
        var shear = Assert.Single(steps, x => x.Title.StartsWith("Aba do banzo", StringComparison.Ordinal));
        Assert.Equal(0.6 * 250e3 * (0.05 - 2 * 0.00475) * 0.00475 / 1.10, shear.Value, 3);
        Assert.Equal(half * Math.Sin(Math.PI / 4) / 2 / shear.Value, shear.Verdict!.Utilization, 3);
        Assert.False(result.Trail.Verdict!.Ok);
        // Um aviso por barra, com a solicitação que comanda cada uma; a comprimida pela N_c,Rd da barra, menor que a da tração.
        var notes = steps.Where(x => x.Id.StartsWith(MinimumForce.StepId, StringComparison.Ordinal)).ToDictionary(x => x.Id);
        Assert.Equal(half, notes["ligacao.forca-minima.3.aviso"].Value, 6);
        Assert.Contains("NBR 14762:2010, 10.1-a", notes["ligacao.forca-minima.3.aviso"].Comment, StringComparison.Ordinal);
        Assert.InRange(notes["ligacao.forca-minima.4.aviso"].Value, 30, 0.95 * half);

        // Ponta do banzo no topo do pilar: contorno 150 + 2·50 = 250 mm, pilar prolongado 50 mm; com t = 4,75 mm o metal-base
        // governa: 0,75·4,75·250·400/2,00 = 178,1 kN contra √(130² + 5²).
        var end = Assert.Single(made.OfType<GenericConnection>(), c => c.Template == nameof(BracingTemplates.ChannelEnd));
        Assert.Equal((5, 1), (end.SupportingMember, end.SupportedMember));
        Assert.Equal(0.05, end.Operations.OfType<ExtendOperation>().Single().Distance, 9);
        var e = ConnectionChecks.Run(model, forces).Single(r => r.Connection == end);
        var filet = e.Trail!.All().Single(x => x.Title.StartsWith("Filete", StringComparison.Ordinal));
        Assert.Equal(0.75 * 0.00475 * 0.25 * 400e3 / 2.00, filet.Value, 3);
        Assert.Equal(Math.Sqrt(130 * 130 + 5 * 5) / filet.Value, filet.Verdict!.Utilization, 3);
    }

    /// <summary>
    /// Diagonal U que sai do topo do pilar (galpão IBLab: a cartela dela cruzava o banzo de baixo a meio metro) vai soldada pelo
    /// contorno, sem prolongar o pilar de novo: 125 + 2·50 = 225 mm, 0,75·2,25·225·400/2,00 = 75,94 kN (L/t ≥ 25).
    /// </summary>
    [Fact]
    public void Diagonal_do_topo_do_pilar_soldada_pelo_contorno()
    {
        var model = Truss();
        var web = model.Members.First(m => m.Id == 3);
        model.AddMember(new Member(6, model.Nodes.First(n => n.Id == 2), model.AddNode(7, -0.5, 0, -0.5), web.Section, web.Material) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var forces = new Forces(new Dictionary<int, (double, double)> { [6] = (20, 0), [3] = (30, 0), [4] = (-30, 0), [1] = (-50, 5), [2] = (-50, 0) });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections;
        var end = Assert.Single(made.OfType<GenericConnection>(), c => c.SupportedMember == 6);
        Assert.Equal((nameof(BracingTemplates.ChannelEnd), 5), (end.Template, end.SupportingMember));
        Assert.Empty(end.Operations.OfType<ExtendOperation>());
        Assert.Single(made.OfType<GenericConnection>(), c => c.SupportedMember == 1 && c.Operations.OfType<ExtendOperation>().Any());

        model.Connections = made;
        var filet = ConnectionChecks.Run(model, forces).Single(r => r.Connection == end).Trail!.All().Single(x => x.Title.StartsWith("Filete", StringComparison.Ordinal));
        Assert.Equal(0.75 * 0.00225 * 0.225 * 400e3 / 2.00, filet.Value, 3);
        // Tracionada com 20 kN: metade da resistência da barra (NBR 14762:2010, 10.1-a).
        Assert.Equal(0.5 * web.Section.Area * 250e3 / 1.10 / filet.Value, filet.Verdict!.Utilization, 3);
    }

    /// <summary>
    /// Banzo U que segue pelo eixo de um pilar I (viga lateral do galpão IBLab nos pilares do meio) não passa por dentro dele:
    /// termina dos dois lados, soldado pelo contorno, e as diagonais do nó também vão ao pilar.
    /// </summary>
    [Fact]
    public void Banzo_que_segue_pelo_pilar_termina_dos_dois_lados()
    {
        var model = Truss();
        var column = model.Members.First(m => m.Id == 5);
        model.AddMember(new Member(7, model.AddNode(8, 0, 0, -4), model.Nodes.First(n => n.Id == 1), column.Section, column.Material) { Design = new MemberDesign { Role = MemberRole.Column } });
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (30, 0), [4] = (-30, 0), [1] = (-50, 5), [2] = (-50, 0) });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>().Where(c => c.Node == 1).ToList();
        Assert.DoesNotContain(made, c => c.Template == nameof(BracingTemplates.ChannelJoint));
        Assert.Equal([1, 2, 3, 4], made.Where(c => c.Template == nameof(BracingTemplates.ChannelEnd) && c.SupportingMember == 7).Select(c => c.SupportedMember).Order());
    }

    /// <summary>
    /// Momento do cordão fora do eixo (NBR 14762:2010, 9.9): sem barra vizinha na borda, o cordão cobre a faixa inteira da
    /// diagonal, e o meio dele fica a (z_min + z_max)/2 do eixo, metade de b_f menos x̄ (U 125 × 50 × 2,25: 25 − 12,1 =
    /// 12,9 mm). Na tração, N/(A·f_y/1,10) + N·e/(W·f_y/1,10), com W = I_min/(b_f − x̄).
    /// </summary>
    [Fact]
    public void Ponta_da_diagonal_leva_o_momento_do_cordao_fora_do_eixo()
    {
        var model = Truss(ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y), Math.PI);
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (45, 0), [4] = (-45, 0), [1] = (-50, 5), [2] = (-50, 0) });
        // Sem os esforços o gerador não põe as chapas que prolongam a aba, e o cordão fica na borda dela.
        var joint = BracingTemplates.Generate(model, new ConnectionPreference()).Connections.OfType<GenericConnection>()
            .Single(c => c.Template == nameof(BracingTemplates.ChannelJoint) && c.Node == 1);
        model.Connections = [joint];
        var web = model.Members.First(m => m.Id == 3);
        var b = web.Section.Bounds!;
        var (e, w) = BracingTemplates.ChannelEccentricity(model, joint, web)!.Value;
        Assert.Equal(Math.Abs(b.ZMin + b.ZMax) / 2, e, 4);
        Assert.Equal(Math.Min(web.Section.InertiaY, web.Section.InertiaZ) / Math.Max(-b.ZMin, b.ZMax), w, 12);

        var fy = SteelGrades.MR250.Fy;
        var n = 0.5 * web.Section.Area * fy / 1.10; // força mínima (10.1-a)
        var expected = n / (web.Section.Area * fy / 1.10) + n * e / (w * fy / 1.10);
        var step = ConnectionChecks.Run(model, forces).Single().Trail!.All().First(s => s.Id.EndsWith("excentricidade", StringComparison.Ordinal) && s.Title is not null
            && s.Symbols.Any(x => x.Name == "N_Rd" && Math.Abs(x.Value - web.Section.Area * fy / 1.10) < 1e-6));
        Assert.Equal(expected, step.Value, 6);
    }

    /// <summary>
    /// Perna do filete: a espessura da mais fina arredondada para cima (2,25 → 3 mm); com a barra acima de 2,5 mm, em que a
    /// garganta limita o filete (NBR 14762:2010, 10.2.3-c), a perna vai até a espessura da borda da aba do banzo, sem passar
    /// dela (NBR 8800:2024, 6.2.6.2): banzo 4,75 → 4 mm.
    /// </summary>
    [Theory]
    [InlineData(0.00475, 0.00225, 0.003)]
    [InlineData(0.00475, 0.003, 0.004)]
    [InlineData(0.003, 0.003, 0.003)]
    [InlineData(0.00225, 0.003, 0.003)]
    public void Perna_do_filete_na_borda_da_aba(double chord, double web, double leg) =>
        Assert.Equal(leg, BracingTemplates.ChannelLeg(chord, web), 9);

    /// <summary>Duas barras que se sobrepõem na borda da aba dividem a sobreposição: montante (90°) e diagonal a 45°.</summary>
    [Fact]
    public void Sobreposicao_sai_metade_de_cada()
    {
        var model = Truss();
        var vertical = model.AddMember(new Member(6, model.Nodes.First(n => n.Id == 1), model.AddNode(7, 0, 0, -0.5), Profile("U 125 x 50 x 2,25"), model.Members.First(m => m.Id == 1).Material)
            { Design = new MemberDesign { Role = MemberRole.Brace } });
        var webs = new[] { model.Members.First(m => m.Id == 4), vertical };
        var feet = BracingTemplates.ChannelFootprints(model, model.Members.First(m => m.Id == 1), 1, webs);
        // Montante: [−25, 25] mm; diagonal: 38,2 ± 35,4 = [2,9, 73,6] mm; sobreposição 22,1 mm, metade de cada.
        var reach = 0.05 - BracingDesign.Section(model.Members.First(m => m.Id == 1))!.Eccentricity;
        var overlap = 0.025 - (reach - 0.025 / Math.Sin(Math.PI / 4));
        Assert.Equal(0.05 - overlap / 2, feet.Single(f => f.Brace.Id == 6).Length, 4);
        Assert.Equal(0.05 / Math.Sin(Math.PI / 4) - overlap / 2, feet.Single(f => f.Brace.Id == 4).Length, 4);
    }

    /// <summary>
    /// Área líquida da tração das barras do nó (NBR 14762:2010, 9.6.2): a diagonal soldada só pelas abas, com soldas
    /// transversais a ela, fica com A_n = 2·50·2,25 = 225 mm² e C_t = 1, como na ruptura da ligação; o banzo que segue pelo
    /// nó e a ponta dele soldada em todo o contorno no pilar, A_n = A e C_t = 1.
    /// </summary>
    [Fact]
    public void Area_liquida_das_barras_do_no_soldado()
    {
        var model = Truss();
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (30, 0), [4] = (-30, 0), [1] = (-50, 5), [2] = (-50, 0) });
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections;
        var net = new ConnectionNetSections(model);
        var web = net.At(3, true)!;
        var (an, ct) = web.ColdFormed(0.0005, 0.00225, false);
        Assert.Equal(2 * 0.05 * 0.00225, an, 9);
        Assert.Equal(1.0, ct, 12);
        Assert.Equal((0.0014, 1.0), net.At(1, true)!.ColdFormed(0.0014, 0.00475, false));
        Assert.Equal((0.0014, 1.0), net.At(1, false)!.ColdFormed(0.0014, 0.00475, false));
        Assert.Equal((0.0014, 1.0), net.At(2, true)!.ColdFormed(0.0014, 0.00475, false));
        // Topo do pilar, onde ele termina apoiando a ponta do banzo: a força passa pela solda do banzo nele, sem furo.
        Assert.True(net.At(5, false)!.Welded);
        Assert.Empty(net.At(5, false)!.Chains);
    }

    /// <summary>
    /// Mão-francesa de cantoneira no banzo U deitado (galpão IBLab, achado do Revit em 26/12): saindo pelo lado aberto do U, a
    /// cartela no plano que contém o banzo encostava só na ponta da aba, com o filete a 46°, fora de 60° a 120° (NBR 8800,
    /// 6.2.6.1). Agora ela vai no plano da diagonal perpendicular ao banzo, encaixada entre as abas com 2 mm de folga e soldada
    /// na alma: a solda cabe em 150 − 2·4,75 − 2·2 = 136,5 mm. Saindo pelo lado da alma, a cartela fica no dorso dela.
    /// O sólido de cada peça é conferido pela conta própria de <see cref="ConnectionSolidAudit"/>.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Mao_francesa_no_banzo_U_vai_encaixada_entre_as_abas(bool open)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        // Deitado com a envolvente girada junto (como no arquivo do galpão): abas no z local.
        var chord = ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y);
        var o = model.AddNode(1, 0, 0, 0);
        model.AddMember(new Member(1, model.AddNode(2, -1, 0, 0), o, chord, steel));
        model.AddMember(new Member(2, o, model.AddNode(3, 1, 0, 0), chord, steel));
        // Lado das abas: z local da envolvente (barra em X, giro nulo, z local para cima).
        var up = Math.Sign(chord.Bounds!.ZMax + chord.Bounds.ZMin) * (open ? 1 : -1);
        var angle = ProfileCatalogs.FindAll("L 50,80 x 4,76").First().ToCoreSection();
        model.AddMember(new Member(3, o, model.AddNode(4, 0, 0.69, 0.724 * up), angle, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (-8, 0), [1] = (-20, 0), [2] = (-20, 0) });
        var gusset = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>()
            .Single(c => c.Template == nameof(BracingTemplates.Gusset));
        var weld = gusset.Operations.OfType<WeldOperation>().Single(w => w.TargetIsMember && w.Target is 1 or 2);
        if (open)
        {
            Assert.True(weld.Weld.Length <= 0.150 - 2 * 0.00475 - 2 * BracingTemplates.SlotGap + 1e-9);
            Assert.True(weld.Weld.Length > 0.12);
        }

        model.Connections = [gusset];
        Assert.DoesNotContain(ConnectionSolidAudit.Check(model, gusset), f => f.Kind != "solda" || f.Found < 0.95 * f.Declared);
        Assert.Null(BracingTemplates.OutOfSquare(model, gusset));
        // Gravada antes da correção 76 (diagonal recuada só até a meia aba, sem a linha de furos no meio dela): não está de viés.
        var cut = gusset.Operations.OfType<CutOperation>().Single(x => x.Member == 3);
        var s = BracingDesign.Section(model.GetMember(3))!;
        var p = BracingTemplates.PlaneOf(model, 1, model.GetMember(3), model.GetMember(1))!;
        var layout = new BraceLayout(2, 0.016, 0.05, 0.03, 0.008, 0, 0, weld.Weld.Leg);
        var leg = BracingTemplates.Geometry(p, s, layout).Start - BracingTemplates.Geometry(p, s, layout, legLine: false).Start;
        // Com as abas do banzo para cima, quem segura a diagonal é a saída do vão entre as abas, e o recuo não muda.
        Assert.True(open || leg > 0.005, $"{leg}");
        var old = new GenericConnection(gusset.Id, gusset.Node, gusset.SupportingMember, gusset.SupportedMember, gusset.Face,
            gusset.Operations.Select(x => x == cut ? cut with { Distance = cut.Distance - leg } : x).ToList(), gusset.OtherMembers) { MemberModels = gusset.MemberModels, Template = gusset.Template };
        Assert.Null(BracingTemplates.OutOfSquare(model, old));
        var result = ConnectionChecks.Run(model, forces).Single();
        Assert.Null(result.Problem);
        Assert.True(result.Trail!.Verdict!.Ok);

        // A mesma ligação gravada de viés (cartela no plano que contém o banzo) reprova com o motivo.
        if (open)
        {
            var plate = gusset.Operations.OfType<PlateOperation>().Single();
            var turned = plate with { At = plate.At with { Plane = plate.At.Plane == PartPlane.XY ? PartPlane.XZ : PartPlane.XY } };
            var skewed = new GenericConnection(gusset.Id, gusset.Node, gusset.SupportingMember, gusset.SupportedMember, gusset.Face,
                gusset.Operations.Select(x => x == plate ? turned : x).ToList(), gusset.OtherMembers) { MemberModels = gusset.MemberModels, Template = gusset.Template };
            model.Connections = [skewed];
            Assert.Contains("fora de 60° a 120°", ConnectionChecks.Run(model, forces).Single().Problem, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Duas mãos-francesas L 50,8 × 3,17 no mesmo nó do banzo U, uma para cada lado (galpão da v1.0, eixos 2 a 4): cada uma
    /// tem a sua cartela, uma de cada lado das cantoneiras, e a aba de fora de uma entrava na cartela da outra (até 1.116 mm³
    /// no nó do meio do vão; achado da frente Revit, 27/12). As pontas recuam até a bissetriz e as cartelas são aparadas nela:
    /// as peças das duas ligações não se tocam, e cada uma segue verificada.
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(0.525)]
    public void Maos_francesas_opostas_no_mesmo_no_nao_se_cruzam(double rise)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var chord = ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y);
        var o = model.AddNode(1, 0, 0, 0);
        model.AddMember(new Member(1, model.AddNode(2, -1, 0, 0), o, chord, steel));
        model.AddMember(new Member(2, o, model.AddNode(3, 1, 0, 0), chord, steel));
        var up = Math.Sign(chord.Bounds!.ZMax + chord.Bounds.ZMin);
        var angle = ProfileCatalogs.FindAll("L 63,50 x 6,35").First().ToCoreSection();
        model.AddMember(new Member(3, o, model.AddNode(4, 0, -0.5, rise * up), angle, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(4, o, model.AddNode(5, 0, 0.5, rise * up), angle, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (-8, 0), [4] = (-8, 0), [1] = (-20, 0), [2] = (-20, 0) });
        var gussets = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>()
            .Where(c => c.Template == nameof(BracingTemplates.Gusset)).ToList();
        Assert.Equal(2, gussets.Count);
        model.Connections = [.. gussets];
        Assert.Empty(ConnectionSolidAudit.CheckNeighbors(model, gussets));
        foreach (var g in gussets)
        {
            Assert.DoesNotContain(ConnectionSolidAudit.Check(model, g), f => f.Kind != "solda" || f.Found < 0.95 * f.Declared);
            Assert.Null(BracingTemplates.OutOfSquare(model, g));
        }

        var results = ConnectionChecks.Run(model, forces);
        // Mais em pé (1 m para 0,5), a cartela entre as abas não cresce até os 45 kN de 6.1.5.2 (a solda dava 1,19): cresce a perna do filete.
        Assert.All(results, r => Assert.True(r.Problem is null && r.Trail!.Verdict!.Ok, r.Problem ?? string.Join(" | ", r.Trail!.All().Where(x => x.Verdict is { Ok: false }).Select(x => $"{x.Title} {x.Verdict!.Utilization:0.00}"))));
        // Cartela aparada: o centro da solda sai da linha da diagonal, e a solda leva N·e. Solda tratada como linha (método
        // elástico: Blodgett, Design of Welded Structures, 1966, 7.4; Salmon, Johnson e Malhas, Steel Structures, 5ª ed., 5.17):
        // cada um dos dois cordões de comprimento L leva M/2 com W = L²/6, pico 3·M/L² por metro, somado ao N/(2·L) da normal;
        // vezes L, a força equivalente por cordão é N/2 + 3·N·e/L.
        var weld = gussets[0].Operations.OfType<WeldOperation>().Single(w => w.TargetIsMember);
        var read = BracingTemplates.Read(model, gussets[0])!;
        Assert.True(read.Geometry.WeldArm > 0.01, $"{read.Geometry.WeldArm}");
        var step = results[0].Trail!.All().Single(x => x.Title?.StartsWith("Solda da cartela no apoio", StringComparison.Ordinal) == true);
        Assert.Contains("momento N·e", step.Title, StringComparison.Ordinal);
        Assert.Equal(weld.Weld.Length, read.Geometry.SupportWeld, 9);
        var (n, e, l) = (45.0, read.Geometry.WeldArm, read.Geometry.SupportWeld);
        Assert.Equal(n / 2 + 3 * n * e / l, step.Verdict!.Utilization * step.Value, 6);
    }

    /// <summary>
    /// Nó do banzo de baixo do galpão da v1.0 (eixos 2 a 4): montante e diagonal U encaixados entre as abas do banzo
    /// U 150 × 50 × 4,75 (U 125 × 50 × 2,25 aqui, U 140 no galpão) e duas mãos-francesas L 50,8 × 3,17 no plano perpendicular,
    /// uma para cada lado. Com a cartela no vão entre as abas, ela atravessava as pontas das barras da treliça (achado de
    /// 27/12): agora reprova como não montável, apontando a barra da outra ligação. Com o vão ocupado, o gerador põe cada
    /// cartela embaixo da alma do U, soldada na largura dele (detalhe típico 2 do projeto IBLab, escolha do João), e a
    /// mão-francesa passa ao lado do U: nada se cruza e as contas passam.
    /// </summary>
    [Fact]
    public void Mao_francesa_com_o_vao_do_U_ocupado_vai_embaixo_da_alma()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var chord = ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y);
        var web = ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 125 x 50 x 4,75").ToCoreSection(BendingAxis.Y);
        var up = Math.Sign(chord.Bounds!.ZMax + chord.Bounds.ZMin);
        var o = model.AddNode(1, 0, 0, 0);
        model.AddMember(new Member(1, model.AddNode(2, -1, 0, 0), o, chord, steel));
        model.AddMember(new Member(2, o, model.AddNode(3, 1, 0, 0), chord, steel));
        var angle = ProfileCatalogs.FindAll("L 63,50 x 6,35").First().ToCoreSection();
        model.AddMember(new Member(5, o, model.AddNode(6, 0, -0.5, 0.525 * up), angle, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(6, o, model.AddNode(7, 0, 0.5, 0.525 * up), angle, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (-5, 0), [4] = (5, 0), [5] = (-8, 0), [6] = (-8, 0), [1] = (-20, 0), [2] = (-20, 0) });
        // Sem as barras da treliça, a cartela vai no vão entre as abas, como antes.
        var old = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>()
            .Select(g => new GenericConnection(100 + g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, g.Operations, g.OtherMembers) { MemberModels = g.MemberModels, Template = g.Template }).ToList();
        Assert.All(old, g => Assert.True(BracingTemplates.PlaneOf(model, 1, model.GetMember(g.SupportedMember), model.GetMember(1))!.IntoChannel));

        model.AddMember(new Member(3, o, model.AddNode(4, 0, 0, 0.525 * up), web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(4, o, model.AddNode(5, -0.5, 0, 0.5 * up), web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>().ToList();
        var joint = made.Single(c => c.Template == nameof(BracingTemplates.ChannelJoint));

        // Cartelas gravadas no vão, com as barras da treliça encaixadas: reprovam pela interferência.
        model.Connections = [joint, .. old];
        Assert.NotEmpty(ConnectionSolidAudit.CheckNeighbors(model, [joint, .. old]));
        Assert.Contains(ConnectionInterference.NeighborMembers(model), h => h.Other == joint.Id && h.Member is 3 or 4);
        // A cartela do lado do dorso da alma do montante cai dentro dele; a do outro lado passa a 1 mm.
        Assert.Contains(ConnectionChecks.Run(model, forces).Where(r => r.Connection.Id != joint.Id), r =>
            r.Trail!.All().Any(x => x.Id.StartsWith("interferencia.vizinha.", StringComparison.Ordinal)));

        // Geradas com o vão ocupado: embaixo da alma.
        var gussets = made.Where(c => c.Template == nameof(BracingTemplates.Gusset)).ToList();
        Assert.Equal(2, gussets.Count);
        model.Connections = [.. made];
        Assert.Empty(ConnectionInterference.NeighborMembers(model));
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.Empty(ConnectionSolidAudit.CheckNeighbors(model, made));
        foreach (var g in gussets)
        {
            var p = BracingTemplates.PlaneOf(model, 1, model.GetMember(g.SupportedMember), model.GetMember(1))!;
            Assert.True(p.Under);
            // Solda em toda a largura da alma; a chapa fica embaixo dela ou ao lado do U.
            Assert.Equal(0.150, g.Operations.OfType<WeldOperation>().Single(w => w.TargetIsMember).Weld.Length, 3);
            var plate = g.Operations.OfType<PlateOperation>().Single();
            Assert.All(plate.Outline, c => Assert.True(-(c.U * p.Nu + c.V * p.Nv) <= -p.Face + 1e-6 || Math.Abs(-c.U * p.Nv + c.V * p.Nu) >= p.Slot + 1e-6, $"{c}"));
            Assert.DoesNotContain(ConnectionSolidAudit.Check(model, g), f => f.Kind != "solda" || f.Found < 0.95 * f.Declared);
        }

        // O nó das barras em U tem conta própria (força mínima da NBR 14762, 10.1-a): aqui, só as cartelas.
        Assert.All(ConnectionChecks.Run(model, forces).Where(r => r.Connection != joint), r => Assert.True(r.Problem is null && r.Trail!.Verdict!.Ok, r.Problem));
    }

    /// <summary>
    /// Banzo de cima com as abas para cima e as diagonais vindo de baixo (galpão IBLab, conferência pelo sólido de 26/12): a
    /// diagonal atravessaria a alma, sem aba onde soldar, e o nó soldado não é montado. Com o banzo girado de 180° (abas para
    /// as diagonais), ele é montado.
    /// </summary>
    [Theory]
    [InlineData(0.0, false)]
    [InlineData(Math.PI, true)]
    public void Diagonal_so_encaixa_pelo_lado_das_abas(double roll, bool nests)
    {
        // Envolvente girada junto com o perfil deitado, como no arquivo do galpão: abas no +z local com giro nulo.
        var model = Truss(ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y), roll);

        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (30, 0), [4] = (-30, 0), [1] = (-50, 5), [2] = (-50, 0) });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>().ToList();
        var joint = made.SingleOrDefault(c => c.Template == nameof(BracingTemplates.ChannelJoint) && c.Node == 1);
        Assert.Equal(nests, joint is not null);

        // O mesmo nó gravado com o banzo de abas para cima (arquivo antigo do galpão) reprova, pedindo para girar o banzo.
        if (joint is not null)
        {
            var up = Truss(ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y));
            up.Connections = [joint];
            Assert.Contains("pelo lado da alma", ConnectionChecks.Run(up, forces).Single().Problem, StringComparison.Ordinal);
        }
    }


    /// <summary>
    /// Montante e duas diagonais a 45° no mesmo nó, com as seções na posição real (envolvente girada): as pontas vão até a
    /// alma do banzo, antes da dobra, e as que se sobrepõem são cortadas pelo plano entre as faces que se encaram, sem se
    /// cruzar (conferência pelo sólido). A borda da aba é dividida pela força: o montante, com 5 kN contra 30 kN das
    /// diagonais, fica com o menor trecho, e o trecho de cada barra não passa da largura dela sobre a borda (b_f/sen θ).
    /// </summary>
    [Fact]
    public void Barras_que_se_sobrepoem_saem_recortadas_sem_se_cruzar()
    {
        var model = Truss(ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y), Math.PI, vertical: true);
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (30, 0), [4] = (-30, 0), [6] = (5, 0), [1] = (-50, 5), [2] = (-50, 0) });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>().ToList();
        var joint = made.Single(c => c.Template == nameof(BracingTemplates.ChannelJoint) && c.Node == 1);
        model.Connections = [.. made];

        Assert.DoesNotContain(ConnectionSolidAudit.Check(model, joint), f => f.Kind == "peças se cruzam");
        var webs = BracingTemplates.ChannelFootprints(model, model.GetMember(1), 1, [.. new[] { 3, 4, 6 }.Select(model.GetMember)], new Dictionary<int, double> { [3] = 30, [4] = 30, [6] = 5 })
            .ToDictionary(w => w.Brace.Id, w => w.Length);
        Assert.Equal([3, 4, 6], BracingTemplates.ReadChannelJoint(model, joint)!.Value.Webs.Select(w => w.Brace.Id).Order());
        Assert.True(webs[6] < webs[3] && webs[6] < webs[4], string.Join(", ", webs));
        Assert.All(webs, w => Assert.InRange(w.Value, 0.005, (w.Key == 6 ? 0.05 : 0.05 / Math.Sin(Math.PI / 4)) + 1e-6));
        // Cada barra para na face de dentro da alma do banzo e, onde encosta numa vizinha, no plano de corte entre as duas.
        Assert.All(webs.Keys, id => Assert.Contains(joint.Operations.OfType<CutOperation>(), c => c.Member == id && c.Part is not null));
    }

    /// <summary>
    /// Chapas que prolongam as abas do banzo (escolha do João, 29/12/2026), quando a solda na borda da aba não leva a força
    /// mínima. Conta à mão, diagonal U 125 × 50 × 2,25 a 45°, com rasgo de 15 mm ao longo dela e lado menor ℓ: a borda de fora da
    /// chapa corta a barra em 50·√2 mm e o rasgo tira 15·√2, então L = ℓ + (ℓ + 15) + 15 + 35·√2 por chapa. Filete com L/t ≥ 25:
    /// 0,75·t·L·f_u/2,00 (NBR 14762:2010, 10.2.3-a). Ruptura: C_t = 1 − 1,2·x/ℓ, com x do meio U = 62,5·31,25/(62,5 + 50) =
    /// 17,36 mm (9.6.2). Na borda da aba, com as duas diagonais simétricas, V = Σ(N/2)·cos 45° e N = (N/2)·sen 45° da maior.
    /// </summary>
    [Fact]
    public void Chapa_prolonga_a_aba_quando_a_solda_na_borda_nao_basta()
    {
        var model = Truss(ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y), Math.PI);
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (30, 0), [4] = (-30, 0), [1] = (-50, 5), [2] = (-50, 0) });
        var joint = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>()
            .Single(c => c.Template == nameof(BracingTemplates.ChannelJoint) && c.Node == 1);
        model.Connections = [joint];
        var plate = BracingTemplates.ReadChannelPlate(model, joint)!;
        Assert.Equal((0.060, 0.00475), (plate.Height, plate.Thickness));
        Assert.Equal(2, joint.Operations.OfType<PlateOperation>().Count());

        var trail = ConnectionChecks.Run(model, forces).Single().Trail!;
        Assert.True(trail.Verdict!.Ok, trail.ToText());
        var web = model.GetMember(3);
        var half = 0.5 * web.Section.Area * 250e3 / 1.10 / 2; // metade da força mínima, por chapa
        var notch = BracingTemplates.ChannelNotchWeld(model, joint, model.GetMember(1), web, plate.Height)!.Value;
        var l = notch.NotchLength;
        var length = 2 * l + 0.030 + 0.035 * Math.Sqrt(2);
        Assert.Equal(length, notch.Length, 4);
        var steps = trail.All().ToList();
        Assert.Equal(0.75 * 0.00225 * Math.Round(length, 4) * 400e3 / 2.00, steps.First(s => s.Title.StartsWith("Filete na borda e no rasgo", StringComparison.Ordinal)).Value, 1);
        var ct = 1 - 1.2 * (0.0625 * 0.03125 / 0.1125) / l;
        Assert.Equal(ct * web.Section.Area * 400e3 / 1.65, steps.Single(s => s.Title.StartsWith("Barra à tração", StringComparison.Ordinal)).Value, 2);

        var root = steps.Single(s => s.Id == "ligacao.no-u.chapa");
        double Of(string name) => root.Symbols.Single(x => x.Name == name).Value;
        // A diagonal comprimida leva metade da N_c,Rd dela, menor que a da tração.
        var pushed = steps.Single(s => s.Id == "ligacao.forca-minima.4.aviso").Value / 2;
        Assert.Equal((half + pushed) * Math.Sqrt(0.5), Of("V"), 6);
        Assert.Equal(half * Math.Sqrt(0.5), Of("N"), 6);
        var (sigma, tau) = (Of("N") / (plate.Length * 0.00475) + 6 * Of("M") / (plate.Length * plate.Length * 0.00475), 1.5 * Of("V") / (plate.Length * 0.00475));
        Assert.Equal(Math.Sqrt(sigma * sigma + 3 * tau * tau), root.Value, 6);

        // Nada se cruza, e a solda declarada existe no sólido.
        Assert.DoesNotContain(ConnectionSolidAudit.Check(model, joint), f => f.Kind == "peças se cruzam");
        Assert.Empty(ConnectionInterference.Members(model, joint));
        // A tração da barra usa o mesmo C_t.
        var (an, one) = new ConnectionNetSections(model).At(3, true)!.ColdFormed(web.Section.Area, 0.00225, false);
        Assert.Equal((ct * web.Section.Area, 1.0), (an, one));
    }

    /// <summary>
    /// Na cumeeira a outra metade do banzo chega dobrada, e a chapa segue a borda da aba dela (galpão IBLab, nós 43, 83, 123,
    /// 163 e 203: reta, ela entrava na aba). Conta: a borda da outra metade cruza a do banzo a t·tan(β/2) do nó e
    /// sobe β, com t a distância da borda ao eixo e β a dobra.
    /// </summary>
    [Fact]
    public void Chapa_na_cumeeira_segue_a_borda_da_outra_metade_do_banzo()
    {
        var model = Truss(ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y), Math.PI, ridge: 0.1);
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (30, 0), [4] = (-30, 0), [1] = (-50, 5), [2] = (-50, 0) });
        var joint = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>()
            .Single(c => c.Template == nameof(BracingTemplates.ChannelJoint) && c.Node == 1);
        var plates = joint.Operations.OfType<PlateOperation>().ToList();
        Assert.Equal(2, plates.Count);
        var bend = 2 * Math.Atan(0.1);
        foreach (var edge in plates.Select(p => p.Outline.Select(q => (q.U, V: Math.Abs(q.V))).ToList()))
        {
            var tip = edge.Min(q => q.V);
            var from = edge.Min(q => q.U);
            Assert.Contains(edge, q => Math.Abs(q.U - tip * 0.1) < 2e-5 && Math.Abs(q.V - tip) < 2e-5);
            Assert.Equal(tip + (tip * 0.1 - from) * Math.Tan(bend), edge.Where(q => q.U < from + 1e-9).Min(q => q.V), 4);
        }

        // Nenhuma chapa (número positivo) entra em outra peça.
        model.Connections = [joint];
        Assert.DoesNotContain(ConnectionSolidAudit.Check(model, joint), f => f.Kind == "peças se cruzam" && f.Where.Split('×').Any(p => p[0] != '-'));
    }

    /// <summary>
    /// Com qualquer divisão das forças, o plano entre o montante e a diagonal não deixa uma lasca de uma atravessar a outra.
    /// Plano quase paralelo a uma das barras vira a face dela (galpão IBLab, nós 114 e 194, 1 mm de cruzamento).
    /// </summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(60)]
    public void Montante_e_diagonal_nao_se_cruzam_com_qualquer_forca(double vertical)
    {
        var model = Truss(ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "U 150 x 50 x 4,75").ToCoreSection(BendingAxis.Y), Math.PI, vertical: true);
        var forces = new Forces(new Dictionary<int, (double, double)> { [3] = (30, 0), [4] = (-30, 0), [6] = (vertical, 0), [1] = (-50, 5), [2] = (-50, 0) });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>().ToList();
        model.Connections = [.. made];
        Assert.DoesNotContain(ConnectionSolidAudit.Check(model, made.Single(c => c.Template == nameof(BracingTemplates.ChannelJoint) && c.Node == 1)), f => f.Kind == "peças se cruzam");
    }
}
