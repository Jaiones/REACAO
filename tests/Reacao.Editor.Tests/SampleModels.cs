using Reacao.Core.Model;

namespace Reacao.Editor.Tests;

/// <summary>Modelos de teste que usam todas as entidades e todos os tipos de carga do formato .reacao.</summary>
internal static class SampleModels
{
    public static readonly Material Steel = new("Aço", 200e6, 78.5, 77e6, 1.2e-5, 7.85);
    public static readonly Material Concrete = new("C30", 26e6, 25, 10.8e6, 1e-5, 2.5);
    // Com a referência ao catálogo, como grava o programa hoje: sem ela, abrir o arquivo liga a seção ao catálogo e o
    // arquivo salvo deixa de ser igual ao original (CatalogLinks).
    public static readonly Section W = new("W 310 x 32,7", 4.2e-3, 6.57e-5, 7.27e-6, 1.3e-7, 2e-3, 2.5e-3, 1.6e-7)
    {
        Profile = new CatalogReference(Reacao.Catalogs.Profiles.ProfileCatalogs.Gerdau.Name, "W 310 x 32,7"),
    };
    public static readonly Section Wsmall = new("W 200 x 15", 1.9e-3, 1.3e-5, 0.9e-6, 0.4e-7);

    /// <summary>Modelo com tudo o que o arquivo guarda.</summary>
    public static StructuralModel Everything()
    {
        var m = new StructuralModel();
        // nós: pórtico, laje (casca) e bloco (sólido)
        for (var i = 0; i < 4; i++)
            m.AddNode(i + 1, i * 4.0, 0, 0);
        m.AddNode(5, 0, 0, 3);
        m.AddNode(6, 4, 0, 3);
        m.AddNode(7, 8, 0, 3);
        m.AddNode(8, 12, 0, 3);
        // laje 4 x 4 em z = 3 com nós 5, 6 e dois novos
        m.AddNode(9, 4, 4, 3);
        m.AddNode(10, 0, 4, 3);
        m.AddNode(11, 8, 4, 3);
        // bloco hexaédrico 1 x 1 x 1 abaixo do nó 1
        var h = new[] { (20, 0.0, 0.0, -1.0), (21, 1, 0, -1), (22, 1, 1, -1), (23, 0, 1, -1), (24, 0, 0, 0), (25, 1, 0, 0), (26, 1, 1, 0), (27, 0, 1, 0) };
        foreach (var (id, x, y, z) in h)
            m.AddNode(id, x, y, z);

        var n = (int id) => m.GetNode(id);
        m.AddMember(new Member(1, n(1), n(5), W, Steel));
        m.AddMember(new Member(2, n(2), n(6), W, Steel) { RollAngle = 90, ConnectionAtStart = EndConnection.Pinned, WarpingRestraint = WarpingRestraint.Both });
        m.AddMember(new Member(3, n(5), n(6), W, Steel)
        {
            SectionAtEnd = Wsmall, InertiaVariation = InertiaVariation.Parabolic,
            OffsetAtStart = new Vector3(0.1, 0, 0), OffsetAtEnd = new Vector3(-0.1, 0, 0),
            Modifiers = StiffnessModifiers.Bending(0.7),
        });
        m.AddMember(new Member(4, n(6), n(7), W, Steel) { ConnectionAtEnd = new EndConnection(My: 5000, Mz: 0) });
        m.AddMember(new Member(5, n(3), n(7), Wsmall, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        m.AddMember(new Member(6, n(4), n(8), W, Concrete) { Foundation = new ElasticFoundation(Ky: 1000, Kz: 2000, KzEnd: 3000) { Contact = FoundationContact.BelowOnly } });
        m.AddMember(new Member(7, n(7), n(8), W, Steel));

        m.AddSupport(Support.Fixed(n(1)));
        m.AddSupport(Support.Pinned(n(2)));
        m.AddSupport(new Support(n(3), [true, true, true, false, false, false], [0, 0, 0, 100, 0, 0]));
        m.AddSupport(new Support(n(4), [false, false, true, false, false, false]) { Axes = Support.AxesInclinedInPlaneXZ(0.3) });
        foreach (var id in new[] { 20, 21, 22, 23 })
            m.AddSupport(Support.Fixed(n(id)));

        m.AddShell(new ShellElement(1, n(5), n(6), n(9), n(10), 0.12, Concrete) { BendingThickness = 0.1, Modifiers = new ShellModifiers(0.8, 0.5), ThinPlate = true });
        m.AddShell(new ShellElement(2, n(6), n(11), n(9), 0.12, Concrete)
        {
            FoundationModulus = 5000, FoundationContact = FoundationContact.BelowOnly,
            Orthotropy = new OrthotropicMaterial(30e6, 20e6, 0.2, 10e6, 8e6, 8e6) { Angle = 15 },
            MaterialDirection = new Vector3(1, 1, 0),
        });
        m.AddSolid(new SolidElement(1, h.Select(x => n(x.Item1)).ToArray(), Concrete));

        m.AddDiaphragm("Piso", n(5), n(6), n(7), n(8));
        m.AddRigidBody("Corpo", n(9), n(10));
        m.AddEqualConstraint("Iguais", [true, false, true, false, false, false], n(11), n(9));

        var g = new LoadCase("G", includeSelfWeight: true) { SelfWeightFactor = 1.05 };
        g.Add(new NodalLoad(n(5), Fx: 1, Fz: -10, My: 2));
        g.Add(new MemberUniformLoad(m.GetMember(3), LoadDirection.GlobalZ, -5));
        g.Add(new MemberDistributedLoad(m.GetMember(4), LoadDirection.LocalZ, -2, -4, 0.5, 3, Projected: true));
        g.Add(new MemberPointLoad(m.GetMember(7), LoadDirection.GlobalZ, -8, 2));
        g.Add(new MemberPointMoment(m.GetMember(7), LoadDirection.LocalY, 3, 1));
        g.Add(new MemberDistributedMoment(m.GetMember(4), LoadDirection.LocalX, 1, 2));
        g.Add(new ShellPressure(m.GetShell(1), -3));
        g.Add(new ShellPressure(m.GetShell(2), -1, ShellLoadDirection.GlobalZ) { NodeValues = [-1, -2, -3], Follower = true });
        g.Add(new ShellPointLoad(m.GetShell(1), new Vector3(2, 2, 3), new Vector3(0, 0, -7)));
        g.Add(new ShellEdgeLoad(m.GetShell(1), 0, new Vector3(0, 0, -1)) { ForceAtEnd = new Vector3(0, 0, -2) });
        g.Add(new SolidFaceLoad(m.GetSolid(1), 5, new Vector3(0, 0, -4)));
        g.Add(new SolidPressure(m.GetSolid(1), 4, 2) { Follower = true });
        m.AddLoadCase(g);

        var t = new LoadCase("Temperatura");
        t.Add(new MemberTemperatureLoad(m.GetMember(3), 20, 5, 0, 30));
        t.Add(new MemberElongation(m.GetMember(7), 0.001));
        t.Add(new ShellTemperature(m.GetShell(1), 15, 10));
        t.Add(new SolidTemperature(m.GetSolid(1), 12));
        t.Add(new SupportDisplacement(n(2), Uz: -0.01));
        m.AddLoadCase(t);

        var q = new LoadCase("Q");
        q.Add(new NodalLoad(n(6), Fz: -20));
        q.Add(new NodalLoad(n(7), Fz: -20));
        m.AddLoadCase(q);
        m.AddLoadCase(new LoadCase("Q"));   // nome repetido também precisa sobreviver

        m.AddCombination("ELU 1", (g, 1.4), (q, 1.5));
        m.AddCombination("Térmica", (g, 1.0), (t, 0.6));
        return m;
    }

    /// <summary>Pórtico simples para testes de edição.</summary>
    public static StructuralModel Frame()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddNode(3, 5, 0, 3);
        m.AddNode(4, 5, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), W, Steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), W, Steel));
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), W, Steel));
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        m.AddSupport(Support.Fixed(m.GetNode(4)));
        var g = new LoadCase("G");
        g.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -10));
        g.Add(new NodalLoad(m.GetNode(2), Fx: 5));
        m.AddLoadCase(g);
        return m;
    }
}
