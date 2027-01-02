using System.Globalization;
using System.Text;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.OpenSees;

public static partial class OpenSeesExporter
{
    /// <summary>Argumento de um comando do OpenSees, escrito em Python e em Tcl.</summary>
    private readonly record struct Arg(string Py, string Tcl);

    /// <summary>Linha do corpo de uma função do script.</summary>
    private abstract record Stmt;

    /// <summary>Comando do OpenSees (<c>ops.nome(args)</c> em Python, <c>nome args</c> em Tcl), com comentário e condição (<c>if</c>) opcionais.</summary>
    private sealed record Cmd(string Name, Arg[] Args, string? Note = null, Arg? When = null) : Stmt;

    /// <summary>Graus impedidos de um nó, pelo auxiliar que respeita os deslocamentos impostos do caso.</summary>
    private sealed record FixStmt(int Tag, bool[] Mask) : Stmt;

    /// <summary>Linha de comentário.</summary>
    private sealed record Remark(string Text) : Stmt;

    private static Arg I(int value)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        return new Arg(text, text);
    }

    private static Arg D(double value)
    {
        var text = F(value);
        return new Arg(text, text);
    }

    private static Arg S(string value) => new($"'{value}'", value);

    /// <summary>Número com todos os algarismos (ida e volta exata), válido em Python e em Tcl.</summary>
    private static string F(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new InvalidOperationException("Valor não finito no modelo exportado.");
        }

        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }

    private static string Py(bool value) => value ? "True" : "False";

    /// <summary>Texto entre aspas para o Tcl (sem substituição de variável nem de comando).</summary>
    private static string TclText(string value)
    {
        var b = new StringBuilder("\"");
        foreach (var c in value)
        {
            b.Append(c switch
            {
                '\\' or '"' or '$' or '[' or ']' or '{' or '}' => "\\" + c,
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => c.ToString(),
            });
        }

        return b.Append('"').ToString();
    }

    /// <summary>Comentário do Tcl: sem chaves nem colchetes, que desequilibrariam o corpo do proc.</summary>
    private static string TclComment(string value) =>
        value.Replace('{', '(').Replace('}', ')').Replace('[', '(').Replace(']', ')').Replace("\\", "/");

    private sealed partial class Exportation
    {
        /// <summary>
        /// A ElasticTimoshenkoBeam não olha a transformação: sem -geomNonlinear ela fica na 1ª ordem, sem aviso. Com ela, a
        /// rigidez geométrica é a consistente (P-Δ e P-δ).
        /// </summary>
        private static readonly Arg TimoshenkoGeometry = new("*([] if transformacao == 'Linear' else ['-geomNonlinear'])", "{*}[expr {$transformacao eq \"Linear\" ? {} : {-geomNonlinear}}]");

        private static readonly Arg Corotational = new("transformacao == 'Corotational'", "$transformacao eq \"Corotational\"");
        private static readonly Arg NotCorotational = new("transformacao != 'Corotational'", "$transformacao ne \"Corotational\"");
        private static readonly Arg SecondOrder = new("transformacao not in ('Linear', 'Corotational')", "$transformacao ni {Linear Corotational}");
        private static readonly Arg FirstOrder = new("transformacao == 'Linear'", "$transformacao eq \"Linear\"");

        // ------------------------------------------------------------------------------------------------------------
        // Corpo do modelo, dos casos de carga e das massas: os mesmos comandos para as duas linguagens.

        private List<Stmt> ModelBody()
        {
            var body = new List<Stmt>
            {
                new Cmd("wipe", Array.Empty<Arg>()),
                new Cmd("model", new[] { S("basic"), S("-ndm"), I(3), S("-ndf"), I(6) }),
                new Remark("Nós"),
            };
            foreach (var n in _nodes.Where(n => !_solidOnly.Contains(n.Id)))
            {
                body.Add(new Cmd("node", new[] { I(_nodeTag[n.Id]), D(n.X), D(n.Y), D(n.Z) }));
            }

            foreach (var d in _detachedNodes)
            {
                body.Add(new Cmd("node", new[] { I(d.Tag), D(d.X), D(d.Y), D(d.Z) }, $"rótula por nó duplicado no nó {d.Node}"));
            }

            foreach (var o in _offsetNodes)
            {
                body.Add(new Cmd("node", new[] { I(o.Tag), D(o.X), D(o.Y), D(o.Z) }, $"fim do trecho rígido da barra {o.Member}"));
            }

            foreach (var p in _plans.Where(p => p.ChainNodes.Length > 0))
            {
                var (s0, s1) = (p.Member.Start, p.Member.End);
                var l = p.Member.Length;
                for (var k = 0; k < p.ChainNodes.Length; k++)
                {
                    var t = p.Chain![k].X1 / l;
                    body.Add(new Cmd("node", new[] { I(p.ChainNodes[k]), D(s0.X + (s1.X - s0.X) * t), D(s0.Y + (s1.Y - s0.Y) * t), D(s0.Z + (s1.Z - s0.Z) * t) }, k == 0 ? $"nós internos da barra {p.Member.Id} de seção variável" : null));
                }
            }

            foreach (var p in _plans.Where(p => p.Foundation is not null))
            {
                var (s0, s1) = (p.Member.Start, p.Member.End);
                var fd = p.Foundation!.Value;
                for (var k = 0; k <= FoundationSegments; k++)
                {
                    var t = (double)k / FoundationSegments;
                    var xyz = new[] { D(s0.X + (s1.X - s0.X) * t), D(s0.Y + (s1.Y - s0.Y) * t), D(s0.Z + (s1.Z - s0.Z) * t) };
                    if (k > 0 && k < FoundationSegments)
                    {
                        body.Add(new Cmd("node", new[] { I(fd.Nodes[k - 1]) }.Concat(xyz).ToArray(), k == 1 ? $"nós internos da barra {p.Member.Id} sobre base elástica" : null));
                    }

                    body.Add(new Cmd("node", new[] { I(fd.Grounds[k]) }.Concat(xyz).ToArray()));
                }
            }

            foreach (var (id, ground) in _ground.Where(g => !_solidOnly.Contains(g.Key)).OrderBy(g => g.Value))
            {
                var n = _model.GetNode(id);
                body.Add(new Cmd("node", new[] { I(ground), D(n.X), D(n.Y), D(n.Z) }, _inclined.ContainsKey(id) ? $"terreno do apoio inclinado do nó {id}" : $"terreno das molas do nó {id}"));
            }

            foreach (var (id, ground) in _shellGround)
            {
                var n = _model.GetNode(id);
                body.Add(new Cmd("node", new[] { I(ground), D(n.X), D(n.Y), D(n.Z) }, $"terreno da base elástica das cascas no nó {id}"));
            }

            if (_solidOnly.Count > 0 || _solidTwin.Count > 0)
            {
                body.Add(new Remark("Nós de sólidos e de cabos: três graus de liberdade (translações)"));
                body.Add(new Cmd("model", new[] { S("basic"), S("-ndm"), I(3), S("-ndf"), I(3) }));
                foreach (var n in _nodes.Where(n => _solidOnly.Contains(n.Id)))
                {
                    body.Add(new Cmd("node", new[] { I(_nodeTag[n.Id]), D(n.X), D(n.Y), D(n.Z) }));
                }

                foreach (var (id, twin) in _solidTwin.OrderBy(t => t.Value))
                {
                    var n = _model.GetNode(id);
                    body.Add(new Cmd("node", new[] { I(twin), D(n.X), D(n.Y), D(n.Z) }, $"nó de três graus ligado ao nó {id}"));
                }

                foreach (var (id, ground) in _ground.Where(g => _solidOnly.Contains(g.Key)).OrderBy(g => g.Value))
                {
                    var n = _model.GetNode(id);
                    body.Add(new Cmd("node", new[] { I(ground), D(n.X), D(n.Y), D(n.Z) }, $"terreno das molas do nó {id}"));
                }

                body.Add(new Cmd("model", new[] { S("basic"), S("-ndm"), I(3), S("-ndf"), I(6) }));
            }

            body.Add(new Remark("Apoios e graus de liberdade impedidos"));
            foreach (var n in _nodes)
            {
                var ndf = Ndf(n.Id);
                var fix = _fixity[n.Id].Take(ndf).ToArray();
                if (_slaveDofs.TryGetValue(n.Id, out var slave))
                {
                    for (var d = 0; d < ndf; d++)
                    {
                        fix[d] &= !slave[d];
                    }
                }

                if (fix.Any(x => x))
                {
                    body.Add(new FixStmt(_nodeTag[n.Id], fix));
                }
            }

            foreach (var (id, ground) in _ground.OrderBy(g => g.Value))
            {
                body.Add(new FixStmt(ground, Enumerable.Repeat(true, Ndf(id)).ToArray()));
            }

            // Nós internos da barra sobre base elástica no modelo plano: fora do plano a barra flambaria sozinha.
            foreach (var inner in _plans.Where(p => _plane && p.Foundation is not null).SelectMany(p => p.Foundation!.Value.Nodes))
            {
                body.Add(new FixStmt(inner, new[] { false, true, false, true, false, true }));
            }

            foreach (var ground in _plans.Where(p => p.Foundation is not null).SelectMany(p => p.Foundation!.Value.Grounds).Concat(_shellGround.Values))
            {
                body.Add(new FixStmt(ground, Enumerable.Repeat(true, 6).ToArray()));
            }

            if (_constraints.Count > 0 || _detachedNodes.Count > 0 || _solidTwin.Count > 0 || _offsetNodes.Count > 0)
            {
                body.Add(new Remark("Restrições entre nós"));
                body.AddRange(_constraints);
                foreach (var p in _plans)
                {
                    foreach (var (end, node) in new[] { (p.DetachedStart, p.Member.Start), (p.DetachedEnd, p.Member.End) })
                    {
                        if (end is { } e && e.Dofs.Length > 0)
                        {
                            body.Add(new Cmd("equalDOF", new[] { I(_nodeTag[node.Id]), I(e.Tag) }.Concat(e.Dofs.Select(I)).ToArray(), $"rótula da barra {p.Member.Id}"));
                        }
                    }
                }

                foreach (var (id, twin) in _solidTwin.OrderBy(t => t.Value))
                {
                    body.Add(new Cmd("equalDOF", new[] { I(_nodeTag[id]), I(twin), I(1), I(2), I(3) }, $"nó de três graus do nó {id}"));
                }
            }

            var material = 0;
            var section = 0;
            if (_ground.Count > 0)
            {
                body.Add(new Remark("Molas de apoio e apoios inclinados (zeroLength entre o nó e o terreno)"));
                foreach (var (id, ground) in _ground.OrderBy(g => g.Value))
                {
                    var s = _model.GetSupport(id)!;
                    var mats = new List<Arg>();
                    var dirs = new List<Arg>();
                    if (_inclined.TryGetValue(id, out var axes))
                    {
                        foreach (var d in Enumerable.Range(0, 6).Where(d => !(_plane && d is 1 or 3 or 5) && (s.Fixes[d] || s.Springs[d] > 0)))
                        {
                            var k = s.Fixes[d] ? _penalty : s.Springs[d];
                            body.Add(new Cmd("uniaxialMaterial", new[] { S("Elastic"), I(++material), D(k) }, s.Fixes[d] ? $"apoio {DofNames[d]}' do nó {id} (penalidade)" : $"mola {DofNames[d]}' do nó {id}"));
                            mats.Add(I(material));
                            dirs.Add(I(d + 1));
                        }

                        var orient = new[] { axes[0, 0], axes[0, 1], axes[0, 2], axes[1, 0], axes[1, 1], axes[1, 2] }.Select(v => D(Clean(v)));
                        body.Add(new Cmd("element", new[] { S("zeroLength"), I(_groundElement[id]), I(ground), I(_nodeTag[id]), S("-mat") }.Concat(mats).Append(S("-dir")).Concat(dirs).Append(S("-orient")).Concat(orient).ToArray()));
                        continue;
                    }

                    foreach (var d in Enumerable.Range(0, Ndf(id)).Where(d => !_fixity[id][d] && s.Springs[d] > 0))
                    {
                        body.Add(new Cmd("uniaxialMaterial", new[] { S("Elastic"), I(++material), D(d == 2 && _pileStiffness.TryGetValue(id, out var pile) ? pile : s.Springs[d]) }, $"mola {DofNames[d]} do nó {id}"));
                        mats.Add(I(material));
                        dirs.Add(I(d + 1));
                    }

                    body.Add(new Cmd("element", new[] { S("zeroLength"), I(_groundElement[id]), I(ground), I(_nodeTag[id]), S("-mat") }.Concat(mats).Append(S("-dir")).Concat(dirs).ToArray()));
                }
            }

            if (_pileLinks.Count > 0)
            {
                body.Add(new Remark("Estacas em grupo: molas verticais que somam a rigidez cheia do grupo (as negativas ligam nó a nó e terreno a terreno)"));
                foreach (var (element, from, to, k) in _pileLinks)
                {
                    body.Add(new Cmd("uniaxialMaterial", new[] { S("Elastic"), I(++material), D(k) }));
                    body.Add(new Cmd("element", new[] { S("zeroLength"), I(element), I(from), I(to), S("-mat"), I(material), S("-dir"), I(3) }));
                }
            }

            if (_plans.Any(p => p.LinkStart is not null || p.LinkEnd is not null))
            {
                body.Add(new Remark("Ligações de ponta (zeroLength nos eixos locais da barra entre o nó e o nó duplicado)"));
                foreach (var p in _plans)
                {
                    var axes = p.Member.LocalAxes();
                    var orient = new[] { axes[0, 0], axes[0, 1], axes[0, 2], axes[1, 0], axes[1, 1], axes[1, 2] }.Select(v => D(Clean(v))).ToArray();
                    foreach (var (link, node, dup, name) in new[] { (p.LinkStart, p.Member.Start, p.DetachedStart, "início"), (p.LinkEnd, p.Member.End, p.DetachedEnd, "fim") })
                    {
                        if (link is not { } l)
                        {
                            continue;
                        }

                        var mats = new List<Arg>();
                        var dirs = new List<Arg>();
                        for (var d = 0; d < 6; d++)
                        {
                            var k = l.Stiffness[d];
                            if (k == 0)
                            {
                                continue;
                            }

                            var rigid = double.IsPositiveInfinity(k);
                            body.Add(new Cmd("uniaxialMaterial", new[] { S("Elastic"), I(++material), D(rigid ? _penalty / PenaltyFactor * LinkPenaltyFactor : k) }, $"barra {p.Member.Id}, {name}: {LocalDofNames[d]} {(rigid ? "rígido (penalidade)" : "mola")}"));
                            mats.Add(I(material));
                            dirs.Add(I(d + 1));
                        }

                        if (mats.Count > 0)
                        {
                            body.Add(new Cmd("element", new[] { S("zeroLength"), I(l.Element), I(_nodeTag[node.Id]), I(dup!.Value.Tag), S("-mat") }.Concat(mats).Append(S("-dir")).Concat(dirs).Append(S("-orient")).Concat(orient).ToArray()));
                        }
                    }
                }
            }

            if (_plans.Count > 0)
            {
                body.Add(new Remark("Barras: transformação com o z local do Reação como vetor do plano x-z"));
            }

            foreach (var p in _plans)
            {
                var m = p.Member;
                var i = p.DetachedStart?.Tag ?? p.OffsetStart ?? _nodeTag[m.Start.Id];
                var j = p.DetachedEnd?.Tag ?? p.OffsetEnd ?? _nodeTag[m.End.Id];
                var e = m.Material.ElasticModulus;
                var massArg = new Arg($"*_massa_barra(massa, {F(p.MassPerLength)})", $"{{*}}[massa_barra $massa {F(p.MassPerLength)}]");
                if (Cables.FirstOrDefault(c => c.Member.Id == m.Id) is { } cable)
                {
                    // Peso por comprimento (para baixo em Z), E, A, L0, dilatação, temperatura, ρ, tolerância do fechamento, subpassos e tipo de massa.
                    body.Add(new Cmd("element", new[]
                    {
                        S("CatenaryCable"), I(p.Tag), I(_solidTwin[m.Start.Id]), I(_solidTwin[m.End.Id]), D(-cable.WeightPerLength), D(e), D(p.A), D(cable.UnstressedLength),
                        D(0.0), D(0.0), D(0.0), D(1e-10), I(1), I(0),
                    }, $"cabo da barra {m.Id}"));
                    continue;
                }

                if (p.Kind == ElementKind.Truss)
                {
                    // Na modal, no espectro e no histórico no tempo (massa informada) a barra de um só sentido trabalha nos
                    // dois, como no Reação: são análises lineares da estrutura descarregada, sem barra frouxa.
                    var slack = new Arg($"0.0 if massa is None else {F(e)}", $"[expr {{$massa < 0 ? 0.0 : {F(e)}}}]");
                    var materialArgs = p.AxialLimit switch
                    {
                        AxialLimit.TensionOnly => new[] { S("Elastic"), I(++material), D(e), D(0.0), slack },
                        AxialLimit.CompressionOnly => new[] { S("Elastic"), I(++material), slack, D(0.0), D(e) },
                        _ => new[] { S("Elastic"), I(++material), D(e) },
                    };
                    // A rigidez depende do estado da barra: par com as duas frouxas, e a flambagem em torno do equilíbrio do caso.
                    Arg[] OneSided(int tag, double k, string mass) => new[]
                    {
                        S("Elastic"), I(tag), new Arg($"*_tirante({m.Id}, {F(k)}, {(p.AxialLimit == AxialLimit.TensionOnly ? 1 : -1)}, {mass})",
                            $"{{*}}[tirante {m.Id} {F(k)} {(p.AxialLimit == AxialLimit.TensionOnly ? 1 : -1)} {(mass == "None" ? "-1" : "$" + mass)}]"),
                    };
                    var stateful = p.AxialLimit != AxialLimit.None && OneSidedTable().Any();
                    if (stateful)
                    {
                        materialArgs = OneSided(material, e, "massa");
                    }

                    body.Add(new Cmd("uniaxialMaterial", materialArgs, p.AxialLimit switch
                    {
                        AxialLimit.TensionOnly => $"barra {m.Id} só de tração",
                        AxialLimit.CompressionOnly => $"barra {m.Id} só de compressão",
                        _ => null,
                    }));
                    if (p.AxialLimit == AxialLimit.None)
                    {
                        body.Add(new Cmd("element", new[]
                        {
                            new Arg("'corotTruss' if transformacao == 'Corotational' else 'Truss'", "[expr {$transformacao eq \"Corotational\" ? \"corotTruss\" : \"Truss\"}]"), I(p.Tag), I(i), I(j), D(p.A), I(material),
                            new Arg($"*_massa_trelica(massa, {F(p.MassPerLength)})", $"{{*}}[massa_trelica $massa {F(p.MassPerLength)}]"),
                        }));
                        continue;
                    }

                    // Na 2ª ordem a barra de um só sentido vai como barra de seção agregada (força normal bilinear,
                    // flexão e torção desprezíveis) com transformação PDelta: ganha a rigidez geométrica N/L que a Truss
                    // não tem, como no Reação. A corotTruss não serve: é de grandes deslocamentos, e a deformação
                    // quadrática dela tensiona o tirante muito além da teoria linearizada (catálogo, "tirante-segunda-ordem").
                    var ea = e * p.A;
                    var axial = ++material;
                    body.Add(new Cmd("uniaxialMaterial", stateful ? OneSided(axial, ea, "None") : p.AxialLimit == AxialLimit.TensionOnly
                        ? new[] { S("Elastic"), I(axial), D(ea), D(0.0), D(0.0) }
                        : new[] { S("Elastic"), I(axial), D(0.0), D(0.0), D(ea) }));
                    var flexure = ++material;
                    body.Add(new Cmd("uniaxialMaterial", new[] { S("Elastic"), I(flexure), D(OneSidedFlexure * ea * m.Length * m.Length) }));
                    body.Add(new Cmd("section", new[] { S("Aggregator"), I(++section), I(axial), S("P"), I(flexure), S("Mz"), I(flexure), S("My"), I(flexure), S("T") }));
                    body.Add(new Cmd("beamIntegration", new[] { S("Legendre"), I(p.Tag), I(section), I(2) }));
                    var z = m.LocalAxes();
                    body.Add(new Cmd("geomTransf", new[] { S("PDelta"), I(p.Tag), D(Clean(z[2, 0])), D(Clean(z[2, 1])), D(Clean(z[2, 2])) }));
                    var truss = $"{I(p.Tag).Py}, {i}, {j}, {F(p.A)}, {material - 2}, *_massa_trelica(massa, {F(p.MassPerLength)})";
                    var trussTcl = $"{p.Tag} {i} {j} {F(p.A)} {material - 2} {{*}}[massa_trelica $massa {F(p.MassPerLength)}]";
                    body.Add(new Cmd("element", new[]
                    {
                        new Arg(
                            $"*(('dispBeamColumn', {p.Tag}, {i}, {j}, {p.Tag}, {p.Tag}) if transformacao in ('PDelta', 'PDeltaNL') else ('corotTruss' if transformacao == 'Corotational' else 'Truss', {truss}))",
                            $"{{*}}[if {{$transformacao in {{PDelta PDeltaNL PDeltaCorda}}}} {{list dispBeamColumn {p.Tag} {i} {j} {p.Tag} {p.Tag}}} else {{concat [expr {{$transformacao eq \"Corotational\" ? \"corotTruss\" : \"Truss\"}}] {trussTcl}}}]"),
                    }));
                    continue;
                }

                var axes = m.LocalAxes();
                var transf = new List<Arg> { new("'PDelta' if transformacao == 'PDeltaNL' else transformacao", "[expr {$transformacao in {PDeltaNL PDeltaCorda} ? \"PDelta\" : $transformacao}]"), I(p.Tag), D(Clean(axes[2, 0])), D(Clean(axes[2, 1])), D(Clean(axes[2, 2])) };
                if ((!m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero) && p.OffsetStart is null && p.OffsetEnd is null)
                {
                    transf.AddRange(new[] { S("-jntOffset"), D(m.OffsetAtStart.X), D(m.OffsetAtStart.Y), D(m.OffsetAtStart.Z), D(m.OffsetAtEnd.X), D(m.OffsetAtEnd.Y), D(m.OffsetAtEnd.Z) });
                }

                body.Add(new Cmd("geomTransf", transf.ToArray()));
                switch (p.Kind)
                {
                    case ElementKind.Elastic or ElementKind.Timoshenko when p.Foundation is { } fd:
                    {
                        // Barra sobre base elástica: trechos iguais e, em cada nó, a base concentrada (k·h/2 de cada trecho
                        // vizinho, com a rigidez em degraus do Reação) numa mola nos eixos locais.
                        var nodes = fd.Nodes.Prepend(i).Append(j).ToArray();
                        for (var k = 0; k < FoundationSegments; k++)
                        {
                            body.Add(new Cmd("element", p.Kind == ElementKind.Timoshenko
                                ? new[] { S("ElasticTimoshenkoBeam"), I(fd.Elements[k]), I(nodes[k]), I(nodes[k + 1]), D(e), D(p.G), D(p.A), D(p.J), D(p.Iy), D(p.Iz), D(p.Asy), D(p.Asz), I(p.Tag), TimoshenkoGeometry }
                                : new[] { S("elasticBeamColumn"), I(fd.Elements[k]), I(nodes[k]), I(nodes[k + 1]), D(p.A), D(e), D(p.G), D(p.J), D(p.Iy), D(p.Iz), I(p.Tag) }, k == 0 ? $"barra {m.Id} sobre base elástica: {FoundationSegments} trechos" : null));
                        }

                        var orient = new[] { axes[0, 0], axes[0, 1], axes[0, 2], axes[1, 0], axes[1, 1], axes[1, 2] }.Select(v => D(Clean(v)));
                        var h = m.Length / FoundationSegments;
                        for (var k = 0; k <= FoundationSegments; k++)
                        {
                            var spring = new double[3];
                            foreach (var segment in new[] { k - 1, k }.Where(x => x >= 0 && x < FoundationSegments))
                            {
                                // Rigidez no meio do trecho do superelemento do Reação (32 trechos) que contém este.
                                var r = m.Foundation!.At((Math.Floor(segment * ReacaoFoundationSegments / (double)FoundationSegments) + 0.5) / ReacaoFoundationSegments);
                                for (var d = 0; d < 3; d++)
                                {
                                    spring[d] += r[d] * h / 2;
                                }
                            }

                            var mats = new List<Arg>();
                            var dirs = new List<Arg>();
                            for (var d = 0; d < 3; d++)
                            {
                                if (spring[d] > 0)
                                {
                                    body.Add(new Cmd("uniaxialMaterial", new[] { S("Elastic"), I(++material), D(spring[d]) }));
                                    mats.Add(I(material));
                                    dirs.Add(I(d + 1));
                                }
                            }

                            body.Add(new Cmd("element", new[] { S("zeroLength"), I(fd.Springs[k]), I(fd.Grounds[k]), I(nodes[k]), S("-mat") }.Concat(mats).Append(S("-dir")).Concat(dirs).Append(S("-orient")).Concat(orient).ToArray()));
                        }

                        break;
                    }

                    case ElementKind.Elastic:
                        var args = new List<Arg> { S("elasticBeamColumn"), I(p.Tag), I(i), I(j), D(p.A), D(e), D(p.G), D(p.J), D(p.Iy), D(p.Iz), I(p.Tag), massArg };
                        var detached = p.DetachedStart is not null || p.DetachedEnd is not null;
                        if (!detached && p.ReleaseZ != 0)
                        {
                            args.AddRange(new[] { S("-releasez"), I(p.ReleaseZ) });
                        }

                        if (!detached && p.ReleaseY != 0)
                        {
                            args.AddRange(new[] { S("-releasey"), I(p.ReleaseY) });
                        }

                        if (HasGeometricStiffness && IsContinuousElastic(p))
                        {
                            // 2ª ordem e flambagem: a barra contínua vai como ElasticTimoshenkoBeam
                            // com -geomNonlinear e área de cisalhamento 10¹² vezes a da seção (sem cortante): Kg = N·Kg
                            // consistente, só com o esforço normal, como no Reação. Ela ignora a carga concentrada ou em
                            // trecho, que vai aos nós pelas forças de engastamento (LoadBody).
                            var g = p.G > 0 ? p.G : e;
                            var jt = p.J > 0 ? p.J : p.Iy;
                            var nl = new[] { I(p.Tag), I(i), I(j), D(e), D(g), D(p.A), D(jt), D(p.Iy), D(p.Iz), D(1e12 * p.A), D(1e12 * p.A), I(p.Tag) }.Select(x => x.Py).ToArray();
                            var nlPy = $"'ElasticTimoshenkoBeam', {string.Join(", ", nl)}, '-geomNonlinear'";
                            var nlTcl = $"ElasticTimoshenkoBeam {string.Join(" ", nl)} -geomNonlinear";
                            var linearPy = string.Join(", ", args.Skip(1).Take(args.Count - 2).Select(x => x.Py));
                            var linearTcl = string.Join(" ", args.Skip(1).Take(args.Count - 2).Select(x => x.Tcl));
                            args = new List<Arg>
                            {
                                new(
                                    $"*(({nlPy}) if transformacao in ('PDelta', 'PDeltaNL') else ('elasticBeamColumn', {linearPy}, {massArg.Py}))",
                                    $"{{*}}[expr {{$transformacao in {{PDelta PDeltaNL}} ? [list {nlTcl}] : [list elasticBeamColumn {linearTcl} {massArg.Tcl}]}}]"),
                            };
                        }

                        body.Add(new Cmd("element", args.ToArray()));
                        if (p.TorsionMass is { } t)
                        {
                            // Inércia de torção da massa consistente igual à do Reação (ρ·(Iy + Iz)): elemento em paralelo
                            // com a diferença, rigidez e massa de translação 10⁻¹² das da barra.
                            body.Add(new Cmd("element", new[]
                            {
                                S("elasticBeamColumn"), I(t.Tag), I(i), I(j), D(1.0), D(t.E), D(t.G), D(t.J), D(t.I), D(t.I), I(p.Tag),
                                new Arg($"*_massa_barra(massa, {F(t.Mass)})", $"{{*}}[massa_barra $massa {F(t.Mass)} 1]"),
                            }, $"inércia de torção da massa da barra {m.Id}"));
                        }

                        break;
                    case ElementKind.Timoshenko:
                        var timoshenko = new[] { S("ElasticTimoshenkoBeam"), I(p.Tag), I(i), I(j), D(e), D(p.G), D(p.A), D(p.J), D(p.Iy), D(p.Iz), D(p.Asy), D(p.Asz), I(p.Tag), massArg, TimoshenkoGeometry };
                        if (!_analyses.Any(x => x is LargeDisplacementRequest))
                        {
                            body.Add(new Cmd("element", timoshenko));
                            break;
                        }

                        // A ElasticTimoshenkoBeam não acompanha a transformação corrotacional: em grandes deslocamentos vai o
                        // elemento formulado em forças, com a seção elástica que inclui o cortante (exato em 2 pontos de Gauss).
                        body.Add(new Cmd("section", new[] { S("Elastic"), I(++section), D(e), D(p.A), D(p.Iz), D(p.Iy), D(p.G), D(p.J), D(p.Asy / p.A), D(p.Asz / p.A) }));
                        body.Add(new Cmd("beamIntegration", new[] { S("Legendre"), I(p.Tag), I(section), I(2) }));
                        body.Add(new Cmd("element", new[] { S("forceBeamColumn"), I(p.Tag), I(i), I(j), I(p.Tag), I(p.Tag) }, When: Corotational));
                        body.Add(new Cmd("element", timoshenko, When: NotCorotational));
                        break;
                    case ElementKind.ForceBased when p.Chain is { } chain:
                    {
                        // Seção variável: cadeia de elementos formulados em forças, cada um com uma seção elástica em
                        // cada ponto de integração do Reação no seu trecho; a massa vai aos nós da barra (MassBody).
                        var gs = p.G > 0 ? p.G : e;
                        for (var k = 0; k < chain.Count; k++)
                        {
                            var (element, x0, x1, pts) = chain[k];
                            var first = section + 1;
                            foreach (var (_, _, r) in pts)
                            {
                                var shearArgs = r[4] > 0 && r[5] > 0 ? new[] { D(r[4] / (gs * r[0] / e)), D(r[5] / (gs * r[0] / e)) } : Array.Empty<Arg>();
                                body.Add(new Cmd("section", new[] { S("Elastic"), I(++section), D(e), D(r[0] / e), D(r[2] / e), D(r[1] / e), D(gs), D(r[3] / gs) }.Concat(shearArgs).ToArray()));
                            }

                            var span = x1 - x0;
                            body.Add(new Cmd("beamIntegration", new[] { S("UserDefined"), I(element), I(pts.Length) }
                                .Concat(Enumerable.Range(first, pts.Length).Select(I))
                                .Concat(pts.Select(t => D((t.X - x0) / span)))
                                .Concat(pts.Select(t => D(t.W / span))).ToArray(), k == 0 ? $"barra {m.Id} de seção variável: {chain.Count} elementos" : null));
                            var ni = k == 0 ? i : p.ChainNodes[k - 1];
                            var nj = k == chain.Count - 1 ? j : p.ChainNodes[k];
                            body.Add(new Cmd("element", new[] { S("forceBeamColumn"), I(element), I(ni), I(nj), I(p.Tag), I(element) }));
                        }

                        break;
                    }

                    case ElementKind.ForceBased:
                        // Mola de ponta exata: um ponto de integração na ponta só com a flexibilidade da mola (peso 1,
                        // rigidez de seção k·L), mais três pontos de Gauss-Legendre com a seção elástica.
                        var length = m.Length;
                        body.Add(new Cmd("section", new[] { S("Elastic"), I(++section), D(e), D(p.A), D(p.Iz), D(p.Iy), D(p.G), D(p.J) }));
                        var elastic = section;
                        int EndSection(double? ky, double? kz, string end)
                        {
                            if (ky is null && kz is null)
                            {
                                return 0;
                            }

                            var parts = new List<Arg>();
                            if (ky is not null)
                            {
                                body.Add(new Cmd("uniaxialMaterial", new[] { S("Elastic"), I(++material), D(ky.Value * length) }, $"mola My {end} da barra {m.Id}: k·L"));
                                parts.AddRange(new[] { I(material), S("My") });
                            }

                            if (kz is not null)
                            {
                                body.Add(new Cmd("uniaxialMaterial", new[] { S("Elastic"), I(++material), D(kz.Value * length) }, $"mola Mz {end} da barra {m.Id}: k·L"));
                                parts.AddRange(new[] { I(material), S("Mz") });
                            }

                            body.Add(new Cmd("section", new[] { S("Aggregator"), I(++section) }.Concat(parts).ToArray()));
                            return section;
                        }

                        var start = EndSection(p.Springs[0], p.Springs[1], "inicial");
                        var finish = EndSection(p.Springs[2], p.Springs[3], "final");
                        var sections = new List<Arg>();
                        var points = new List<Arg>();
                        var weights = new List<Arg>();
                        if (start != 0)
                        {
                            sections.Add(I(start));
                            points.Add(D(0.0));
                            weights.Add(D(1.0));
                        }

                        for (var k = 0; k < 3; k++)
                        {
                            sections.Add(I(elastic));
                            points.Add(new Arg($"GAUSS[{k}]", $"$::GAUSS({k})"));
                            weights.Add(new Arg($"PESOS[{k}]", $"$::PESOS({k})"));
                        }

                        if (finish != 0)
                        {
                            sections.Add(I(finish));
                            points.Add(D(1.0));
                            weights.Add(D(1.0));
                        }

                        body.Add(new Cmd("beamIntegration", new[] { S("UserDefined"), I(p.Tag), I(sections.Count) }.Concat(sections).Concat(points).Concat(weights).ToArray()));
                        body.Add(new Cmd("element", new[]
                        {
                            S("forceBeamColumn"), I(p.Tag), I(i), I(j), I(p.Tag), I(p.Tag),
                            new Arg($"*_massa_barra(massa, {F(p.MassPerLength)}, False)", $"{{*}}[massa_barra $massa {F(p.MassPerLength)} 0]"),
                        }));
                        break;
                }
            }

            if (_shellPlans.Count > 0)
            {
                body.Add(new Remark("Cascas: ASDShellQ4 e ASDShellT3 (membrana com deformação assumida e flexão MITC4) com seção elástica (massa levada aos nós)"));
                foreach (var ((e, nu, t, ratio, twist, ribbed), tag) in _shellSections.OrderBy(s => s.Value))
                {
                    if (twist != 1 || ribbed)
                    {
                        LayeredShell(body, 1000 + tag, e, nu, t, ratio, twist, ribbed);
                        continue;
                    }

                    body.Add(new Cmd("section", new[] { S("ElasticMembranePlateSection"), I(1000 + tag), D(e), D(nu), D(t), D(0.0), D(ratio) }));
                }

                foreach (var s in _shellPlans)
                {
                    var args = new[] { S(s.Shell.IsTriangle ? "ASDShellT3" : "ASDShellQ4"), I(s.Tag) }.Concat(s.Shell.Nodes.Select(n => I(_nodeTag[n.Id]))).Append(I(1000 + s.Section));
                    if (s.Shell.Modifiers is { } modifiers && (modifiers.Twist != 1 || modifiers.Ribbed))
                    {
                        // A torção reduzida vale na direção das nervuras ou no x do elemento, que não é o do ASDShellQ4 em malha distorcida.
                        var (x, _, normal, _) = s.Shell.LocalAxes();
                        if (modifiers.Direction is { } d && (d - normal * Vector3.Dot(d, normal)) is var inPlane && inPlane.Length > 1e-9 * d.Length)
                        {
                            x = inPlane;
                        }

                        args = args.Concat(new[] { S("-local"), D(Clean(x.X)), D(Clean(x.Y)), D(Clean(x.Z)) });
                    }

                    if (HasSecondOrder || _analyses.Any(a => a is LargeDisplacementRequest))
                    {
                        // A força interna do -corotational tem a rigidez geométrica; a matriz tangente (3.8), não: ver _geometrica_cascas.
                        // A capa sobre nervuras (Topping) fica linear no P-Delta: só com a flexão reduzida dela, a força no plano a faria flambar sozinha.
                        args = args.Append(s.Shell.Modifiers is { Topping: true }
                            ? new Arg("*(['-corotational'] if transformacao == 'Corotational' else [])", "{*}[expr {$transformacao eq {Corotational} ? {-corotational} : {}}]")
                            : new Arg("*(['-corotational'] if transformacao in ('PDelta', 'Corotational') else [])", "{*}[expr {$transformacao in {PDelta Corotational} ? {-corotational} : {}}]"));
                    }

                    body.Add(new Cmd("element", args.ToArray(), $"casca {s.Shell.Id}"));
                }

                if (_shellGround.Count > 0)
                {
                    // Matriz consistente kᵢⱼ = k·∫NᵢNⱼ dA montada por molas: −kᵢⱼ entre cada par de nós e Σⱼkᵢⱼ de cada nó ao terreno.
                    body.Add(new Remark("Base elástica das cascas: molas na normal que somam a matriz consistente de Winkler (as negativas ligam os nós entre si)"));
                    foreach (var s in _shellPlans.Where(s => s.Springs.Length > 0))
                    {
                        var integrals = ShellShapeIntegrals(s.Shell);
                        var (x, _, z, _) = s.Shell.LocalAxes();
                        var pairs = PairsOf(s.Shell);
                        // Base de um só sentido: sai do modelo nas cascas que _equilibrio achou descoladas; a modal a mantém, como no Reação.
                        Arg? when = s.Shell.FoundationContact == FoundationContact.Both ? null
                            : new($"massa is not None or {s.Shell.Id} not in DESCOLADAS", $"$massa >= 0 || {s.Shell.Id} ni $::DESCOLADAS");
                        for (var p = 0; p < pairs.Length; p++)
                        {
                            var (i, j) = pairs[p];
                            var area = i == j ? Enumerable.Range(0, s.Shell.Nodes.Count).Sum(k => integrals[i, k]) : -integrals[i, j];
                            var from = i == j ? _shellGround[s.Shell.Nodes[i].Id] : _nodeTag[s.Shell.Nodes[i].Id];
                            body.Add(new Cmd("uniaxialMaterial", new[] { S("Elastic"), I(++material), D(s.Shell.FoundationModulus * area) }));
                            body.Add(new Cmd("element", new[] { S("zeroLength"), I(s.Springs[p]), I(from), I(_nodeTag[s.Shell.Nodes[j].Id]), S("-mat"), I(material), S("-dir"), I(1), S("-orient"), D(Clean(z.X)), D(Clean(z.Y)), D(Clean(z.Z)), D(Clean(x.X)), D(Clean(x.Y)), D(Clean(x.Z)) }, p == 0 ? $"base da casca {s.Shell.Id}" : null, when));
                        }
                    }
                }
            }

            if (_solidPlans.Count > 0)
            {
                body.Add(new Remark("Sólidos: tetraedros de 4 nós e hexaedros (SSPbrick) com material elástico isotrópico (massa levada aos nós)"));
                foreach (var ((e, nu), tag) in _solidMaterials.OrderBy(s => s.Value))
                {
                    body.Add(new Cmd("nDMaterial", new[] { S("ElasticIsotropic"), I(tag), D(e), D(nu), D(0.0) }));
                }

                foreach (var s in _solidPlans)
                {
                    var nodes = s.Solid.Nodes.Select(n => I(_solidTwin.TryGetValue(n.Id, out var twin) ? twin : _nodeTag[n.Id]));
                    body.Add(new Cmd("element", new[] { S(s.Solid.IsHexahedron ? "SSPbrick" : "FourNodeTetrahedron"), I(s.Tag) }.Concat(nodes).Append(I(s.Material)).ToArray(), $"sólido {s.Solid.Id}"));
                }
            }

            return body;
        }

        /// <summary>Gauss-Legendre de 3 pontos em [-1, 1].</summary>
        private static readonly (double Xi, double W)[] GaussLinear = { (-Math.Sqrt(0.6), 5.0 / 9), (0, 8.0 / 9), (Math.Sqrt(0.6), 5.0 / 9) };

        /// <summary>Componentes locais (x, y, z) de uma carga de valor unitário na direção dada.</summary>
        private static double[] LocalUnit(double[,] axes, LoadDirection direction, bool projected)
        {
            var k = (int)direction;
            if (k < 3)
            {
                var unit = new double[3];
                unit[k] = 1;
                return unit;
            }

            k -= 3;
            var factor = projected ? Math.Sqrt(Math.Max(0, 1 - axes[0, k] * axes[0, k])) : 1.0;
            return new[] { Clean(axes[0, k]) * factor, Clean(axes[1, k]) * factor, Clean(axes[2, k]) * factor };
        }

        /// <summary>Carga por metro na barra inteira num caso (peso próprio, uniformes, distribuídas constantes), em eixos locais.</summary>
        private static double[] UniformLocal(Member m, LoadCase c)
        {
            var axes = m.LocalAxes();
            var uniform = new double[3];
            void AddUniform(double[] unit, double value)
            {
                for (var d = 0; d < 3; d++)
                {
                    uniform[d] += unit[d] * value;
                }
            }

            if (c.IncludeSelfWeight)
            {
                AddUniform(LocalUnit(axes, LoadDirection.GlobalZ, false), -m.Material.UnitWeight * m.Section.Area * c.SelfWeightFactor);
            }

            foreach (var l in c.UniformLoads.Where(l => ReferenceEquals(l.Member, m)))
            {
                AddUniform(LocalUnit(axes, l.Direction, l.Projected), l.Value);
            }

            foreach (var l in c.DistributedLoads.Where(l => ReferenceEquals(l.Member, m) && IsFullUniform(l)))
            {
                AddUniform(LocalUnit(axes, l.Direction, l.Projected), l.StartValue);
            }

            return uniform;
        }

        /// <summary>
        /// Forças de engastamento (eixos locais, 12 valores) da carga uniforme das barras de um só sentido em cada
        /// análise estática: a barra biarticulada leva q·L/2 a cada ponta. O script soma às pontas da barra que trabalha.
        /// </summary>
        private IEnumerable<(int Index, IReadOnlyList<(int Member, double[] Forces)> Members)> FixedEndTable() =>
            _analyses.Select((a, i) => (Analysis: a, Index: i))
                .Where(x => x.Analysis is StaticAnalysis or TimeHistoryRequest { History.Load: not null })
                .Select(x =>
                {
                    var c = x.Analysis is StaticAnalysis s ? s.LoadCase : ((TimeHistoryRequest)x.Analysis).History.Load!;
                    var list = _plans.Where(p => p.Kind == ElementKind.Truss && p.AxialLimit != AxialLimit.None)
                        .Select(p => (p.Member.Id, Q: UniformLocal(p.Member, c), p.Member.Length))
                        .Where(t => t.Q.Any(v => v != 0))
                        .Select(t =>
                        {
                            var h = t.Q.Select(v => -v * t.Length / 2).ToArray();
                            return (t.Id, new[] { h[0], h[1], h[2], 0.0, 0.0, 0.0, h[0], h[1], h[2], 0.0, 0.0, 0.0 });
                        })
                        .Concat(_plans.Where(p => UsesFixedEndLoads(p) || (x.Analysis is StaticAnalysis { SecondOrder: true } && IsContinuousElastic(p)))
                            .Select(p => (p.Member.Id, F: FixedEndLocal(p, c)))
                            .Where(t => t.F.Any(v => v != 0)))
                        .Concat(_plans.Where(p => HasImposedLoads(p.Member, c)).Select(p => (p.Member.Id, ImposedFixedEnd(p, c))))
                        .GroupBy(t => t.Item1)
                        .Select(g => (g.Key, g.Select(t => t.Item2).Aggregate((x, y) => x.Zip(y, (u, v) => u + v).ToArray())))
                        .ToList();
                    return (x.Index, (IReadOnlyList<(int, double[])>)list);
                })
                .Where(x => x.Item2.Count > 0);

        /// <summary>Forças de engastamento das cargas concentradas e em trecho, em eixos globais (12 valores); nulo = sem carga.</summary>
        private double[]? FixedEndGlobal(MemberPlan p, LoadCase c)
        {
            if (p.Chain is null && LocalPointLoads(p.Member, c).Count == 0)
            {
                return null;
            }

            return ToGlobal(p.Member, FixedEndLocal(p, c));
        }

        /// <summary>
        /// Forças nas pontas da barra (12 valores, eixos locais) levadas aos nós nos eixos globais: com trecho rígido, o
        /// momento no nó ganha r × F.
        /// </summary>
        private static double[] ToGlobal(Member m, double[] local)
        {
            var axes = m.LocalAxes();
            var global = new double[12];
            for (var block = 0; block < 4; block++)
            {
                for (var k = 0; k < 3; k++)
                {
                    global[3 * block + k] = local[3 * block] * axes[0, k] + local[3 * block + 1] * axes[1, k] + local[3 * block + 2] * axes[2, k];
                }
            }

            foreach (var (at, r) in new[] { (0, m.OffsetAtStart), (6, m.OffsetAtEnd) })
            {
                var moment = Vector3.Cross(r, new Vector3(global[at], global[at + 1], global[at + 2]));
                global[at + 3] += moment.X;
                global[at + 4] += moment.Y;
                global[at + 5] += moment.Z;
            }

            return global;
        }

        /// <summary>
        /// Corpo da função de um caso de carga e os graus com deslocamento imposto (que não recebem fix). Com
        /// <paramref name="nodalOnly"/> (grandes deslocamentos), toda carga de barra vai aos nós pelas forças de
        /// engastamento na geometria inicial, como no Reação, em vez de eleLoad (que acompanharia a barra deformada).
        /// </summary>
        private (List<Stmt> Body, List<(int Tag, int Dof)> Released) LoadBody(LoadCase c, bool nodalOnly = false, bool geometric = false)
        {
            bool FixedEnd(MemberPlan p) => UsesFixedEndLoads(p) || (geometric && IsContinuousElastic(p));
            var body = new List<Stmt>();
            var nodal = new SortedDictionary<int, double[]>();
            void AddNodal(int nodeId, IReadOnlyList<double> values)
            {
                var v = nodal.TryGetValue(nodeId, out var existing) ? existing : nodal[nodeId] = new double[6];
                for (var d = 0; d < values.Count; d++)
                {
                    v[d] += _plane && d is 1 or 3 or 5 ? 0 : values[d];
                }
            }

            foreach (var l in c.NodalLoads)
            {
                AddNodal(l.Node.Id, new[] { l.Fx, l.Fy, l.Fz, l.Mx, l.My, l.Mz });
            }

            foreach (var (node, force) in ShellNodalLoads(c).Concat(SolidNodalLoads(c)))
            {
                AddNodal(node, force);
            }

            if (nodalOnly)
            {
                foreach (var p in _plans.Where(p => p.Kind != ElementKind.Truss))
                {
                    var m = p.Member;
                    var q = UniformLocal(m, c);
                    var points = LocalPointLoads(m, c);
                    if (q.Any(x => x != 0))
                    {
                        points.AddRange(GaussLinear.Select(g => ((1 + g.Xi) * m.Length / 2, q.Select(v => v * g.W * m.Length / 2).ToArray())));
                    }

                    if (points.Count == 0)
                    {
                        continue;
                    }

                    var global = ToGlobal(m, FixedEndForces(Hinged(p), m.Material.ElasticModulus, points));
                    AddNodal(m.Start.Id, global.Take(6).Select(v => -v).ToArray());
                    AddNodal(m.End.Id, global.Skip(6).Select(v => -v).ToArray());
                }
            }

            // Momentos ao longo da barra, temperatura e variação de comprimento: forças de engastamento aos nós.
            foreach (var p in _plans.Where(p => HasImposedLoads(p.Member, c)))
            {
                var global = ToGlobal(p.Member, ImposedFixedEnd(p, c));
                AddNodal(p.Member.Start.Id, global.Take(6).Select(v => -v).ToArray());
                AddNodal(p.Member.End.Id, global.Skip(6).Select(v => -v).ToArray());
            }

            // Barra de um só sentido (treliça bilinear): a carga uniforme vai metade para cada nó, como na barra
            // biarticulada do Reação; as forças de engastamento voltam às pontas no resultado (ENGASTAMENTO). Nos
            // grandes deslocamentos, toda treliça.
            foreach (var p in _plans.Where(p => p.Kind == ElementKind.Truss && (nodalOnly || p.AxialLimit != AxialLimit.None)))
            {
                var m = p.Member;
                var q = UniformLocal(m, c);
                var axes = m.LocalAxes();
                var half = Enumerable.Range(0, 3).Select(k => (q[0] * axes[0, k] + q[1] * axes[1, k] + q[2] * axes[2, k]) * m.Length / 2).ToArray();
                if (half.Any(x => x != 0))
                {
                    AddNodal(m.Start.Id, half);
                    AddNodal(m.End.Id, half);
                }
            }

            // Timoshenko e ligação semirrígida: carga concentrada ou em trecho pelas forças de engastamento.
            // A ponta num nó duplicado recebe a carga nele, não no nó do modelo.
            var detachedLoads = new List<(int Tag, double[] Force)>();
            foreach (var p in _plans.Where(p => !nodalOnly && FixedEnd(p)))
            {
                var f = FixedEndGlobal(p, c);
                if (f is null)
                {
                    continue;
                }

                foreach (var (dup, node, part) in new[] { (p.DetachedStart, p.Member.Start, f.Take(6)), (p.DetachedEnd, p.Member.End, f.Skip(6)) })
                {
                    var force = part.Select(v => -v).ToArray();
                    if (dup is { } d)
                    {
                        detachedLoads.Add((d.Tag, force));
                    }
                    else
                    {
                        AddNodal(node.Id, force);
                    }
                }
            }

            foreach (var (id, v) in nodal.Where(n => n.Value.Any(x => x != 0)))
            {
                body.Add(new Cmd("load", new[] { I(_nodeTag[id]) }.Concat(v.Take(Ndf(id)).Select(D)).ToArray()));
            }

            foreach (var (tag, v) in detachedLoads.Where(l => l.Force.Any(x => x != 0)))
            {
                body.Add(new Cmd("load", new[] { I(tag) }.Concat(v.Select((x, d) => D(_plane && d is 1 or 3 or 5 ? 0 : x))).ToArray()));
            }

            foreach (var p in _plans.Where(p => !nodalOnly && p.Kind != ElementKind.Truss && p.Chain is null))
            {
                var m = p.Member;
                var axes = m.LocalAxes();
                var length = m.Length;
                double[] Local(LoadDirection direction, bool projected) => LocalUnit(axes, direction, projected);
                // Elementos da barra com o trecho [x0, x1] de cada um: um só, ou os trechos da barra sobre base elástica.
                var pieces = p.Foundation is { } fd
                    ? fd.Elements.Select((tag, k) => (Tag: tag, X0: length * k / fd.Elements.Length, X1: length * (k + 1) / fd.Elements.Length)).ToArray()
                    : new[] { (Tag: p.Tag, X0: 0.0, X1: length) };
                var uniform = UniformLocal(m, c);
                if (uniform.Any(x => x != 0))
                {
                    foreach (var piece in pieces)
                    {
                        body.Add(new Cmd("eleLoad", new[] { S("-ele"), I(piece.Tag), S("-type"), S("-beamUniform"), D(uniform[1]), D(uniform[2]), D(uniform[0]) }));
                    }
                }

                if (FixedEnd(p))
                {
                    continue;
                }

                foreach (var l in c.DistributedLoads.Where(l => ReferenceEquals(l.Member, m) && !IsFullUniform(l)))
                {
                    var u = Local(l.Direction, l.Projected);
                    var lo = l.StartPosition;
                    var hi = l.EndPosition ?? length;
                    if (hi <= lo || l.StartValue == 0 && l.EndValue == 0)
                    {
                        continue;
                    }

                    double At(double x) => l.StartValue + (l.EndValue - l.StartValue) * (x - lo) / (hi - lo);
                    foreach (var piece in pieces.Where(q => q.X1 > lo && q.X0 < hi))
                    {
                        var span = piece.X1 - piece.X0;
                        var x0 = Math.Max(lo, piece.X0);
                        var x1 = Math.Min(hi, piece.X1);
                        var a = (x0 - piece.X0) / span;
                        var b = (x1 - piece.X0) / span;
                        if (l.StartValue == l.EndValue)
                        {
                            body.Add(new Cmd("eleLoad", new[] { S("-ele"), I(piece.Tag), S("-type"), S("-beamUniform"), D(u[1] * l.StartValue), D(u[2] * l.StartValue), D(u[0] * l.StartValue), D(a), D(b) }));
                            continue;
                        }

                        // Carga linearmente variável: o OpenSees 3.8 ignora os valores finais da -beamUniform no espaço. Três
                        // cargas concentradas nos pontos de Gauss do trecho dão as forças de engastamento exatas da barra
                        // elástica (carga linear × influência cúbica = grau 4; Gauss de 3 pontos é exato até o grau 5).
                        var half = (x1 - x0) / 2;
                        foreach (var (xi, w) in GaussLinear)
                        {
                            var t = (1 + xi) / 2;
                            var value = At(x0 + (x1 - x0) * t) * w * half;
                            body.Add(new Cmd("eleLoad", new[] { S("-ele"), I(piece.Tag), S("-type"), S("-beamPoint"), D(u[1] * value), D(u[2] * value), D(a + (b - a) * t), D(u[0] * value) }));
                        }
                    }
                }

                foreach (var l in c.PointLoads.Where(l => ReferenceEquals(l.Member, m) && l.Value != 0))
                {
                    var u = Local(l.Direction, false);
                    var piece = pieces.FirstOrDefault(q => l.Position < q.X1, pieces[^1]);
                    body.Add(new Cmd("eleLoad", new[] { S("-ele"), I(piece.Tag), S("-type"), S("-beamPoint"), D(u[1] * l.Value), D(u[2] * l.Value), D((l.Position - piece.X0) / (piece.X1 - piece.X0)), D(u[0] * l.Value) }));
                }
            }

            // Recalques: deslocamento imposto no grau fixo do nó ou, com mola ou apoio inclinado, no terreno.
            var released = new List<(int Tag, int Dof)>();
            foreach (var d in c.SupportDisplacements.OrderBy(d => d.Node.Id))
            {
                var support = _model.GetSupport(d.Node.Id);
                if (support is null)
                {
                    continue;
                }

                if (_inclined.TryGetValue(d.Node.Id, out var axes))
                {
                    // Valores nos eixos do apoio (só nos graus com apoio ou mola) levados aos eixos globais do terreno.
                    var local = Enumerable.Range(0, 6).Select(k => (support.Fixes[k] || support.Springs[k] > 0) && !(_plane && k is 1 or 3 or 5) ? d.Values[k] : 0.0).ToArray();
                    for (var k = 0; k < 6; k++)
                    {
                        var block = k < 3 ? 0 : 3;
                        var row = k - block;
                        var value = 0.0;
                        for (var r = 0; r < 3; r++)
                        {
                            value += axes[r, row] * local[block + r];
                        }

                        if (Math.Abs(value) <= 1e-300)
                        {
                            continue;
                        }

                        var ground = _ground[d.Node.Id];
                        body.Add(new Cmd("sp", new[] { I(ground), I(k + 1), D(value) }, $"recalque do apoio inclinado do nó {d.Node.Id}"));
                        released.Add((ground, k + 1));
                    }

                    continue;
                }

                for (var k = 0; k < Ndf(d.Node.Id); k++)
                {
                    if (d.Values[k] == 0 || (_plane && k is 1 or 3 or 5))
                    {
                        continue;
                    }

                    int tag;
                    if (support.Fixes[k])
                    {
                        tag = _nodeTag[d.Node.Id];
                    }
                    else if (support.Springs[k] > 0)
                    {
                        tag = _ground[d.Node.Id];
                    }
                    else
                    {
                        continue; // grau sem apoio nem mola: o Reação também ignora (RECALQUE_IGNORADO)
                    }

                    body.Add(new Cmd("sp", new[] { I(tag), I(k + 1), D(d.Values[k]) }, $"recalque {DofNames[k]} do nó {d.Node.Id}"));
                    released.Add((tag, k + 1));
                }
            }

            return (body, released);
        }

        /// <param name="membersAtNodes">
        /// Massa das barras toda nos nós, com os elementos sem massa (histórico no tempo): o esforço de extremidade do
        /// OpenSees inclui a inércia da massa do próprio elemento, e o do Reação é K·u.
        /// </param>
        private List<Stmt> MassBody(ModalOptions options, bool membersAtNodes = false)
        {
            var masses = new SortedDictionary<int, double[]>();
            void Add(int nodeId, IReadOnlyList<double> values)
            {
                var v = masses.TryGetValue(nodeId, out var existing) ? existing : masses[nodeId] = new double[6];
                for (var d = 0; d < values.Count; d++)
                {
                    v[d] += _plane && d is 1 or 3 or 5 ? 0 : values[d];
                }
            }

            foreach (var m in options.NodalMasses)
            {
                Add(m.Node.Id, m.Values);
            }

            if (options.MaterialMass)
            {
                // Barra em cadeia (seção variável ou base elástica): ρ·Ā·L/2 em cada nó da barra, como no Reação; os nós internos sem massa.
                foreach (var p in _plans.Where(p => (p.Chain is not null || p.Foundation is not null || membersAtNodes) && p.MassPerLength > 0))
                {
                    var half = p.MassPerLength * p.Member.Length / 2;
                    Add(p.Member.Start.Id, new[] { half, half, half });
                    Add(p.Member.End.Id, new[] { half, half, half });
                }

                // Cascas: massa concentrada do Reação, ρ·t·A dividida igualmente entre os nós, só nas translações.
                foreach (var s in _shellPlans.Select(p => p.Shell).Where(s => s.Material.MassDensity > 0))
                {
                    var nodal = s.Material.MassDensity * s.Thickness * s.Area / s.Nodes.Count;
                    foreach (var n in s.Nodes)
                    {
                        Add(n.Id, new[] { nodal, nodal, nodal });
                    }
                }

                // Sólidos: massa concentrada do Reação (diagonal da consistente escalada, HRZ).
                foreach (var s in _solidPlans.Select(p => p.Solid).Where(s => s.Material.MassDensity > 0))
                {
                    var shares = SolidShares(s, lumped: true);
                    for (var k = 0; k < s.Nodes.Count; k++)
                    {
                        var m = s.Material.MassDensity * shares[k];
                        Add(s.Nodes[k].Id, new[] { m, m, m });
                    }
                }
            }

            // O comando mass do OpenSees lê tantos valores quanto o ndf do construtor de modelo atual: os nós só de
            // sólidos (ndf 3) recebem a massa com o construtor trocado para ndf 3 e depois devolvido a 6.
            if (membersAtNodes)
            {
                // Massa em grau fixo não entra no Reação; no OpenSees a excitação da base a levaria à reação.
                foreach (var (id, v) in masses)
                {
                    if (_model.GetSupport(id) is { } support)
                    {
                        for (var d = 0; d < 6; d++)
                        {
                            v[d] = support.Fixes[d] ? 0 : v[d];
                        }
                    }
                }
            }

            var body = new List<Stmt>();
            var nonzero = masses.Where(m => m.Value.Any(x => x != 0)).ToList();
            foreach (var (id, v) in nonzero.Where(m => Ndf(m.Key) == 6))
            {
                body.Add(new Cmd("mass", new[] { I(_nodeTag[id]) }.Concat(v.Select(D)).ToArray()));
            }

            var three = nonzero.Where(m => Ndf(m.Key) == 3).ToList();
            if (three.Count > 0)
            {
                body.Add(new Cmd("model", new[] { S("basic"), S("-ndm"), I(3), S("-ndf"), I(3) }));
                foreach (var (id, v) in three)
                {
                    body.Add(new Cmd("mass", new[] { I(_nodeTag[id]) }.Concat(v.Take(3).Select(D)).ToArray()));
                }

                body.Add(new Cmd("model", new[] { S("basic"), S("-ndm"), I(3), S("-ndf"), I(6) }));
            }

            return body;
        }

        // ------------------------------------------------------------------------------------------------------------
        // Cargas equivalentes de cascas e sólidos, calculadas aqui como o Reação calcula (integração exata).

        private IEnumerable<(int Node, double[] Force)> ShellNodalLoads(LoadCase c)
        {
            foreach (var s in _shellPlans.Select(p => p.Shell))
            {
                var integrals = ShellShapeIntegrals(s);
                var total = new double[s.Nodes.Count, 3];
                void Add(Vector3 direction, IReadOnlyList<double> nodeValues)
                {
                    for (var i = 0; i < s.Nodes.Count; i++)
                    {
                        var f = 0.0;
                        for (var j = 0; j < s.Nodes.Count; j++)
                        {
                            f += integrals[i, j] * nodeValues[j];
                        }

                        total[i, 0] += direction.X * f;
                        total[i, 1] += direction.Y * f;
                        total[i, 2] += direction.Z * f;
                    }
                }

                if (c.IncludeSelfWeight && s.Material.UnitWeight != 0)
                {
                    Add(new Vector3(0, 0, -1), Enumerable.Repeat(s.Material.UnitWeight * s.Thickness * c.SelfWeightFactor, s.Nodes.Count).ToArray());
                }

                foreach (var l in c.ShellPressures.Where(l => ReferenceEquals(l.Shell, s)))
                {
                    var direction = l.Direction switch
                    {
                        ShellLoadDirection.GlobalX => new Vector3(1, 0, 0),
                        ShellLoadDirection.GlobalY => new Vector3(0, 1, 0),
                        ShellLoadDirection.GlobalZ => new Vector3(0, 0, 1),
                        _ => s.LocalAxes().Z,
                    };
                    Add(direction, l.NodeValues ?? Enumerable.Repeat(l.Value, s.Nodes.Count).ToArray());
                }

                foreach (var l in c.ShellPointLoads.Where(l => ReferenceEquals(l.Shell, s)))
                {
                    var shape = ShellShapeAt(s, l.Point)!; // fora do elemento já bloqueou no planejamento
                    for (var i = 0; i < s.Nodes.Count; i++)
                    {
                        total[i, 0] += shape[i] * l.Force.X;
                        total[i, 1] += shape[i] * l.Force.Y;
                        total[i, 2] += shape[i] * l.Force.Z;
                    }
                }

                // Elemento empenado: a força atua na projeção do nó no plano médio, a −h·z do nó (como no Reação).
                var (px, py, height) = ShellPlane(s);
                var (x, y, z, _) = s.LocalAxes();
                var couples = new Vector3[s.Nodes.Count];
                var hot = c.ShellTemperatures.Where(l => ReferenceEquals(l.Shell, s)).ToArray();
                if (hot.Length > 0)
                {
                    // Dilatação impedida, σ = E·α·ΔT/(1 − ν) nas duas direções: a tensão uniforme equilibra-se nos lados do elemento, com
                    // N·L/2 em cada nó na normal do lado e M·L/2 em torno do lado (Timoshenko e Woinowsky-Krieger, art. 14).
                    var f = s.Modifiers ?? new ShellModifiers();
                    var tb = s.BendingThickness ?? s.Thickness;
                    var modulus = s.Material.ElasticModulus * s.Material.ThermalExpansion;
                    var force = modulus / (1 - s.PoissonRatio) * s.Thickness * f.Membrane * hot.Sum(l => l.Uniform);
                    var couple = modulus / (f.Ribbed ? 1 : 1 - s.PoissonRatio) * tb * tb * tb / 12 * f.Bending * hot.Sum(l => l.Gradient);
                    for (var i = 0; i < s.Nodes.Count; i++)
                    {
                        var j = (i + 1) % s.Nodes.Count;
                        var normal = (x * (py[j] - py[i]) + y * (px[i] - px[j])) * 0.5; // normal externa × L/2
                        foreach (var k in new[] { i, j })
                        {
                            total[k, 0] += normal.X * force;
                            total[k, 1] += normal.Y * force;
                            total[k, 2] += normal.Z * force;
                            couples[k] += Vector3.Cross(z, normal) * couple;
                        }
                    }
                }

                for (var i = 0; i < s.Nodes.Count; i++)
                {
                    var force = new Vector3(total[i, 0], total[i, 1], total[i, 2]);
                    if (!force.IsZero || !couples[i].IsZero)
                    {
                        var moment = Vector3.Cross(z * -height[i], force) + couples[i];
                        yield return (s.Nodes[i].Id, new[] { force.X, force.Y, force.Z, moment.X, moment.Y, moment.Z });
                    }
                }

                foreach (var l in c.ShellEdgeLoads.Where(l => ReferenceEquals(l.Shell, s)))
                {
                    // Carga linear no lado: (2·q1 + q2)·L/6 no primeiro nó e (q1 + 2·q2)·L/6 no segundo.
                    var a = s.Nodes[l.Edge];
                    var b = s.Nodes[(l.Edge + 1) % s.Nodes.Count];
                    var sixth = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z).Length / 6;
                    var end = l.ForceAtEnd ?? l.Force;
                    var fa = (l.Force * 2 + end) * sixth;
                    var fb = (l.Force + end * 2) * sixth;
                    yield return (a.Id, new[] { fa.X, fa.Y, fa.Z });
                    yield return (b.Id, new[] { fb.X, fb.Y, fb.Z });
                }
            }
        }

        /// <summary>Nós do quadrilátero no plano médio (x, y) e a distância de cada um a ele (elemento empenado).</summary>
        private static (double[] X, double[] Y, double[] Height) ShellPlane(ShellElement s)
        {
            var (x, y, z, center) = s.LocalAxes();
            var d = s.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z) - center).ToArray();
            return (d.Select(p => Vector3.Dot(p, x)).ToArray(), d.Select(p => Vector3.Dot(p, y)).ToArray(), d.Select(p => Vector3.Dot(p, z)).ToArray());
        }

        /// <summary>
        /// Funções de forma (coordenadas de área no triângulo) num ponto global, projetado no plano médio (coordenadas naturais
        /// por Newton); nulo quando o ponto cai fora do elemento, com a folga do Reação (10⁻⁶).
        /// </summary>
        private static double[]? ShellShapeAt(ShellElement s, Vector3 point)
        {
            var (ex, ey, _, center) = s.LocalAxes();
            var (px, py, _) = ShellPlane(s);
            var (x, y) = (Vector3.Dot(point - center, ex), Vector3.Dot(point - center, ey));
            if (s.IsTriangle)
            {
                double Twice(double x1, double y1, double x2, double y2) => (x1 - x) * (y2 - y) - (x2 - x) * (y1 - y);
                var areas = Enumerable.Range(0, 3).Select(i => Twice(px[(i + 1) % 3], py[(i + 1) % 3], px[(i + 2) % 3], py[(i + 2) % 3])).ToArray();
                var shape = areas.Select(v => v / areas.Sum()).ToArray();
                return shape.All(v => v >= -1e-6) ? shape : null;
            }

            var xi = new[] { -1.0, 1.0, 1.0, -1.0 };
            var eta = new[] { -1.0, -1.0, 1.0, 1.0 };
            var n = new double[4];
            double a = 0, b = 0;
            for (var iteration = 0; iteration < 30; iteration++)
            {
                double rx = x, ry = y, xa = 0, xb = 0, ya = 0, yb = 0;
                for (var k = 0; k < 4; k++)
                {
                    n[k] = 0.25 * (1 + xi[k] * a) * (1 + eta[k] * b);
                    rx -= n[k] * px[k];
                    ry -= n[k] * py[k];
                    xa += 0.25 * xi[k] * (1 + eta[k] * b) * px[k];
                    ya += 0.25 * xi[k] * (1 + eta[k] * b) * py[k];
                    xb += 0.25 * eta[k] * (1 + xi[k] * a) * px[k];
                    yb += 0.25 * eta[k] * (1 + xi[k] * a) * py[k];
                }

                var det = xa * yb - xb * ya;
                var (da, db) = ((yb * rx - xb * ry) / det, (xa * ry - ya * rx) / det);
                if (Math.Abs(da) + Math.Abs(db) < 1e-13)
                {
                    break;
                }

                a += da;
                b += db;
            }

            return Math.Abs(a) <= 1 + 1e-6 && Math.Abs(b) <= 1 + 1e-6 ? n : null;
        }

        /// <summary>∫ Nᵢ·Nⱼ dA no plano: A·(1 + δᵢⱼ)/12 no triângulo e Gauss 2 × 2 no quadrilátero bilinear (exatos).</summary>
        private static double[,] ShellShapeIntegrals(ShellElement s)
        {
            if (s.IsTriangle)
            {
                var t = new double[3, 3];
                for (var k = 0; k < 9; k++)
                {
                    t[k / 3, k % 3] = s.Area / (k / 3 == k % 3 ? 6 : 12);
                }

                return t;
            }

            var (px, py, _) = ShellPlane(s);
            var result = new double[4, 4];
            var g = 1 / Math.Sqrt(3);
            var xi = new[] { -1.0, 1.0, 1.0, -1.0 };
            var eta = new[] { -1.0, -1.0, 1.0, 1.0 };
            foreach (var a in new[] { -g, g })
            {
                foreach (var b in new[] { -g, g })
                {
                    var n = new double[4];
                    double dxdxi = 0, dxdeta = 0, dydxi = 0, dydeta = 0;
                    for (var k = 0; k < 4; k++)
                    {
                        n[k] = 0.25 * (1 + xi[k] * a) * (1 + eta[k] * b);
                        var nxi = 0.25 * xi[k] * (1 + eta[k] * b);
                        var neta = 0.25 * eta[k] * (1 + xi[k] * a);
                        dxdxi += nxi * px[k];
                        dxdeta += neta * px[k];
                        dydxi += nxi * py[k];
                        dydeta += neta * py[k];
                    }

                    var det = Math.Abs(dxdxi * dydeta - dxdeta * dydxi);
                    for (var i = 0; i < 4; i++)
                    {
                        for (var j = 0; j < 4; j++)
                        {
                            result[i, j] += n[i] * n[j] * det;
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Casca de torção reduzida e nervurada em duas direções (<see cref="ShellModifiers.Twist"/> e <see cref="ShellModifiers.Ribbed"/>):
        /// a seção elástica do OpenSees é isotrópica na flexão. Vai em três camadas ortotrópicas de espessura fictícia, integradas
        /// no meio de cada uma: as de fora (0,1·H a ±0,45·H) dão a matriz de flexão inteira e um quarto da membrana; a do meio,
        /// com z = 0, só completa a membrana. H sai dessa divisão. O cortante é 5/6 do de <c>ElasticMembranePlateSection</c>, que já o traz.
        /// </summary>
        private static void LayeredShell(List<Stmt> body, int tag, double e, double nu, double t, double ratio, double twist, bool ribbed)
        {
            var g = e / (2 * (1 + nu));
            var c = e / (1 - nu * nu);
            var h = t * Math.Sqrt(ratio / (12 * 0.2025 * 0.25));
            double outer = 0.25 * t / (0.2 * h), shear = 5.0 / 6 * ratio * g * t / h;
            var (b11, b12) = ribbed ? (e, 0.0) : (c, c * nu);
            double m11 = (c - 0.25 * b11) * t / (0.8 * h), m12 = (c * nu - 0.25 * b12) * t / (0.8 * h), m66 = g * (1 - 0.25 * twist) * t / (0.8 * h);
            var material = 100000 + 4 * tag;
            void Layer(int k, double ex, double nuxy, double gxy)
            {
                body.Add(new Cmd("nDMaterial", new[] { S("ElasticOrthotropic"), I(material + 2 * k), D(ex), D(ex), D(ex), D(nuxy), D(0.0), D(0.0), D(gxy), D(shear), D(shear) }));
                body.Add(new Cmd("nDMaterial", new[] { S("PlateFiber"), I(material + 2 * k + 1), I(material + 2 * k) }));
            }

            Layer(0, outer * e, ribbed ? 0 : nu, outer * g * twist);
            Layer(1, m11 - m12 * m12 / m11, m12 / m11, m66);
            body.Add(new Cmd("section", new[] { S("LayeredShell"), I(tag), I(3), I(material + 1), D(0.1 * h), I(material + 3), D(0.8 * h), I(material + 1), D(0.1 * h) }, "laje de torção reduzida: três camadas com a membrana e a flexão do Reação"));
        }

        /// <summary>
        /// Cascas da flambagem: nós no OpenSees, coordenadas, (E, ν, t), normal z, e os vetores que tiram a rotação de
        /// corpo rígido no plano: ω = Σ wᵢ·uᵢ (rotação no centro do elemento) e o giro do nó, rᵢ = z × (Xᵢ − Xc).
        /// </summary>
        private IEnumerable<(int[] Nodes, double[][] Points, double[] Section, double[] Z, double[][] W, double[][] R)> BucklingShellTable()
        {
            if (!_analyses.Any(a => a is BucklingRequest))
            {
                yield break;
            }

            var sections = _shellSections.ToDictionary(s => s.Value, s => s.Key);
            static double[] A(Vector3 v) => new[] { v.X, v.Y, v.Z };
            foreach (var plan in _shellPlans.Where(p => p.Shell.Modifiers is not { Topping: true })) // a capa fica linear, como no P-Delta
            {
                var (x, y, z, center) = plan.Shell.LocalAxes();
                var p = plan.Shell.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).ToArray();
                var w = Enumerable.Range(0, 4).Select(i =>
                {
                    // No centro: ∂Nᵢ/∂x = (y do nó seguinte − y do anterior)/(2·área) e ∂Nᵢ/∂y = −(x seguinte − x anterior)/(2·área).
                    var d = p[(i + 1) % 4] - p[(i + 3) % 4];
                    var dx = Vector3.Dot(d, y) / (2 * plan.Shell.Area);
                    var dy = -Vector3.Dot(d, x) / (2 * plan.Shell.Area);
                    return A((y * dx - x * dy) * 0.5);
                }).ToArray();
                // Só a membrana conta aqui: a laje de torção reduzida entra pela seção isotrópica de mesma membrana.
                var (e, nu, t, ratio, _, _) = sections[plan.Section];
                yield return (plan.Shell.Nodes.Select(n => _nodeTag[n.Id]).ToArray(), p.Select(A).ToArray(), new[] { e, nu, t, 0.0, ratio }, A(z), w, p.Select(q => A(Vector3.Cross(z, q - center))).ToArray());
            }
        }

        /// <summary>Nós de casca que são escravos de corpo rígido, com o mestre e a posição a partir dele.</summary>
        private IEnumerable<(int Slave, int Master, double[] Arm)> RigidShellNodes()
        {
            var nodes = _model.Shells.SelectMany(s => s.Nodes).Select(n => n.Id).ToHashSet();
            return _model.RigidBodies.SelectMany(b => b.Nodes.Skip(1).Where(n => nodes.Contains(n.Id))
                .Select(n => (n.Id, b.Nodes[0].Id, new[] { n.X - b.Nodes[0].X, n.Y - b.Nodes[0].Y, n.Z - b.Nodes[0].Z })));
        }

        private IEnumerable<(int Member, int Tag, int Sense)> OneSidedTable() =>
            _analyses.Any(a => a is BucklingRequest) || (_model.BracingPairs.Count > 0 && _analyses.Any(a => a is StaticAnalysis))
            ? _plans.Where(p => p.AxialLimit != AxialLimit.None).Select(p => (p.Member.Id, p.Tag, p.AxialLimit == AxialLimit.TensionOnly ? 1 : -1))
            : Array.Empty<(int, int, int)>();

        /// <summary>Cascas com base de um só sentido: nós e normal, no sentido em que o deslocamento médio descola a casca.</summary>
        private IEnumerable<(int Shell, int[] Nodes, double[] Away)> OneSidedBases() =>
            from s in _shellPlans
            where s.Springs.Length > 0 && s.Shell.FoundationContact != FoundationContact.Both
            let z = s.Shell.LocalAxes().Z * (s.Shell.FoundationContact == FoundationContact.BelowOnly ? 1 : -1)
            select (s.Shell.Id, s.Shell.Nodes.Select(n => _nodeTag[n.Id]).ToArray(), new[] { Clean(z.X), Clean(z.Y), Clean(z.Z) });

        private IEnumerable<(int Slave, int Master, double[] Arm)> RigidShellTable() => _analyses.Any(a => a is BucklingRequest)
            ? RigidShellNodes().Select(r => (_nodeTag[r.Slave], _nodeTag[r.Master], r.Arm))
            : Enumerable.Empty<(int, int, double[])>();

        private IEnumerable<(int Node, double[] Force)> SolidNodalLoads(LoadCase c)
        {
            foreach (var s in _solidPlans.Select(p => p.Solid))
            {
                var force = new double[s.Nodes.Count, 3];
                if (c.IncludeSelfWeight && s.Material.UnitWeight != 0)
                {
                    var shares = SolidShares(s);
                    for (var k = 0; k < s.Nodes.Count; k++)
                    {
                        force[k, 2] -= s.Material.UnitWeight * c.SelfWeightFactor * shares[k];
                    }
                }

                void Face(int face, Vector3 traction)
                {
                    var nodes = s.Faces[face];
                    var (area, _) = FaceAreaAndNormal(s, face);

                    // Face triangular plana do tetraedro linear: área/3 em cada canto.
                    foreach (var k in nodes)
                    {
                        force[k, 0] += traction.X * area / 3;
                        force[k, 1] += traction.Y * area / 3;
                        force[k, 2] += traction.Z * area / 3;
                    }
                }

                foreach (var l in c.SolidFaceLoads.Where(l => ReferenceEquals(l.Solid, s)))
                {
                    Face(l.Face, l.Traction);
                }

                foreach (var l in c.SolidPressures.Where(l => ReferenceEquals(l.Solid, s)))
                {
                    var (_, normal) = FaceAreaAndNormal(s, l.Face);
                    Face(l.Face, normal * -l.Value);
                }

                for (var k = 0; k < s.Nodes.Count; k++)
                {
                    if (force[k, 0] != 0 || force[k, 1] != 0 || force[k, 2] != 0)
                    {
                        yield return (s.Nodes[k].Id, new[] { force[k, 0], force[k, 1], force[k, 2] });
                    }
                }
            }
        }

        private static (double Area, Vector3 Normal) FaceAreaAndNormal(SolidElement s, int face)
        {
            var f = s.Faces[face];
            var a = s.Nodes[f[0]];
            var b = s.Nodes[f[1]];
            var c = s.Nodes[f[2]];
            var u = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
            var v = new Vector3(c.X - a.X, c.Y - a.Y, c.Z - a.Z);
            var n = new Vector3(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X);
            var length = Math.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
            return (length / 2, n * (1 / length));
        }

        /// <summary>
        /// Volume de cada nó, como no Reação: ∫Nᵢ dV na força de volume e, com <paramref name="lumped"/>, a diagonal da
        /// massa consistente escalada para somar V (HRZ). No tetraedro linear as duas dão V/4; no hexaedro, Gauss 2 × 2 × 2
        /// com as funções trilineares.
        /// </summary>
        private static double[] SolidShares(SolidElement s, bool lumped = false)
        {
            if (!s.IsHexahedron)
            {
                return Enumerable.Repeat(Math.Abs(SolidVolume(s)) / 4, 4).ToArray();
            }

            var shares = new double[8];
            var volume = 0.0;
            foreach (var (n, dv) in HexaPoints(s))
            {
                volume += dv;
                for (var i = 0; i < 8; i++)
                {
                    shares[i] += (lumped ? n[i] * n[i] : n[i]) * dv;
                }
            }

            var sum = shares.Sum();
            return lumped ? shares.Select(x => volume * x / sum).ToArray() : shares;
        }
    }

    /// <summary>
    /// Pontos de Gauss 2 × 2 × 2 do hexaedro trilinear: funções de forma Nᵢ e dV = det J (peso 1), na ordem de nós do
    /// Reação (face −ζ: −−, +−, ++, −+; depois a face +ζ).
    /// </summary>
    private static IEnumerable<(double[] N, double DV)> HexaPoints(SolidElement s)
    {
        double[] hx = { -1, 1, 1, -1, -1, 1, 1, -1 };
        double[] hy = { -1, -1, 1, 1, -1, -1, 1, 1 };
        double[] hz = { -1, -1, -1, -1, 1, 1, 1, 1 };
        var g = 1 / Math.Sqrt(3);
        foreach (var (a, b, c) in from a in new[] { -g, g } from b in new[] { -g, g } from c in new[] { -g, g } select (a, b, c))
        {
            var n = new double[8];
            var j = new double[3, 3];
            for (var i = 0; i < 8; i++)
            {
                n[i] = (1 + hx[i] * a) * (1 + hy[i] * b) * (1 + hz[i] * c) / 8;
                var d = new[] { hx[i] * (1 + hy[i] * b) * (1 + hz[i] * c) / 8, hy[i] * (1 + hx[i] * a) * (1 + hz[i] * c) / 8, hz[i] * (1 + hx[i] * a) * (1 + hy[i] * b) / 8 };
                var p = new[] { s.Nodes[i].X, s.Nodes[i].Y, s.Nodes[i].Z };
                for (var r = 0; r < 3; r++)
                {
                    for (var q = 0; q < 3; q++)
                    {
                        j[r, q] += d[r] * p[q];
                    }
                }
            }

            var det = j[0, 0] * (j[1, 1] * j[2, 2] - j[1, 2] * j[2, 1]) - j[0, 1] * (j[1, 0] * j[2, 2] - j[1, 2] * j[2, 0]) + j[0, 2] * (j[1, 0] * j[2, 1] - j[1, 1] * j[2, 0]);
            yield return (n, det);
        }
    }

    /// <summary>Volume do sólido: tetraedro pelos quatro cantos (arestas retas), hexaedro por Gauss 2 × 2 × 2.</summary>
    private static double SolidVolume(SolidElement s)
    {
        if (s.IsHexahedron)
        {
            return HexaPoints(s).Sum(x => x.DV);
        }

        var p = s.Nodes;
        double X(int i) => p[i].X - p[0].X;
        double Y(int i) => p[i].Y - p[0].Y;
        double Z(int i) => p[i].Z - p[0].Z;
        return (X(1) * (Y(2) * Z(3) - Z(2) * Y(3)) - Y(1) * (X(2) * Z(3) - Z(2) * X(3)) + Z(1) * (X(2) * Y(3) - Y(2) * X(3))) / 6;
    }
}
