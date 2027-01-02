using System.Globalization;
using System.Text;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.OpenSees;

public static partial class OpenSeesExporter
{
    private sealed partial class Exportation
    {
        /// <summary>Monta o script na linguagem pedida.</summary>
        public string Write(ScriptLanguage language)
        {
            var model = ModelBody();
            var loads = new Dictionary<int, (List<Stmt> Body, List<(int Tag, int Dof)> Released)>();
            var masses = new Dictionary<int, List<Stmt>>();
            for (var i = 0; i < _analyses.Count; i++)
            {
                switch (_analyses[i])
                {
                    case StaticAnalysis s:
                        loads[i] = LoadBody(s.LoadCase, geometric: s.SecondOrder);
                        break;
                    case BucklingRequest b:
                        loads[i] = LoadBody(b.LoadCase, geometric: true);
                        break;
                    case LargeDisplacementRequest ld:
                        loads[i] = LoadBody(ld.LoadCase, nodalOnly: true);
                        break;
                    case TimeHistoryRequest th:
                        masses[i] = MassBody(th.Options ?? new ModalOptions(), membersAtNodes: true);
                        if (th.History.Load is { } historyLoad)
                        {
                            loads[i] = LoadBody(historyLoad);
                        }

                        break;
                    case ModalRequest m:
                        masses[i] = MassBody(m.Options ?? new ModalOptions());
                        break;
                }
            }

            return language == ScriptLanguage.Tcl ? WriteTcl(model, loads, masses) : WritePython(model, loads, masses);
        }

        /// <summary>
        /// Algum nó mestre está preso em parte dos graus que os dependentes usam? Com restrições por transformação, o
        /// OpenSees 3.8 devolve errado o deslocamento desse mestre a partir do segundo passo (medido: coluna em
        /// balanço, 129 mm em dois passos contra 86 mm). Com todos os graus livres ou todos presos, acerta.
        /// </summary>
        private static bool PartlyFixedMaster(List<Stmt> model)
        {
            var masks = model.OfType<FixStmt>().ToDictionary(f => f.Tag, f => f.Mask);
            int Int(Arg a) => int.Parse(a.Tcl, CultureInfo.InvariantCulture);
            return model.OfType<Cmd>().Any(c =>
            {
                var (master, dofs) = c.Name switch
                {
                    "rigidLink" => (Int(c.Args[1]), Enumerable.Range(1, 6)),
                    "rigidDiaphragm" => (Int(c.Args[1]), new[] { 1, 2, 6 }),
                    "equalDOF" => (Int(c.Args[0]), c.Args.Skip(2).Select(Int)),
                    _ => (0, Enumerable.Empty<int>()),
                };
                return masks.TryGetValue(master, out var mask) && dofs.Select(d => mask[d - 1]).Distinct().Count() > 1;
            });
        }

        private string Header(string comment) =>
            $"{comment} Modelo {(_plane ? "plano XZ (exportado como espacial com Uy, Rx e Rz impedidos)" : "espacial")}: {_nodes.Count} nós, {_members.Count} barras, {_model.Shells.Count} cascas, {_model.Solids.Count} sólidos.";

        // ------------------------------------------------------------------------------------------------------------
        // Python (OpenSeesPy)

        private string WritePython(List<Stmt> model, Dictionary<int, (List<Stmt> Body, List<(int Tag, int Dof)> Released)> loads, Dictionary<int, List<Stmt>> masses)
        {
            var w = new StringBuilder();
            void Line(string text = "") => w.Append(text).Append('\n');
            void Body(IEnumerable<Stmt> statements)
            {
                var any = false;
                foreach (var s in statements)
                {
                    any |= s is not Remark;
                    Line("    " + RenderPython(s));
                }

                if (!any)
                {
                    Line("    pass");
                }
            }

            Line("# -*- coding: utf-8 -*-");
            Line($"# Script do OpenSeesPy gerado pelo Reação (ponte OpenSees, formato {FormatVersion}).");
            Line("# Não edite: é gerado de novo a cada análise. Tabela de correspondência: docs/opensees/correspondencia.md.");
            Line(Header("#"));
            Line("# Unidades: as do modelo (o Reação não converte). Eixos globais e locais iguais aos do Reação.");
            Line("# O OpenSees é um programa externo, com licença própria da Universidade da Califórnia:");
            Line("# https://opensees.berkeley.edu/OpenSees/copyright.php");
            Line("import json");
            Line("import math");
            Line("import platform");
            Line("import sys");
            Line();
            Line("import openseespy.opensees as ops");
            Line();
            Line("SAIDA = sys.argv[1] if len(sys.argv) > 1 else 'resultado.json'");
            Line();
            Line("# Número do Reação -> (identificador no OpenSees, graus de liberdade).");
            Line($"NOS = {{{string.Join(", ", _nodes.Select(n => $"{n.Id}: ({_nodeTag[n.Id]}, {Ndf(n.Id)})"))}}}");
            Line("# Apoios: nó do Reação -> (nó no OpenSees, graus fixos do apoio, nó do terreno das molas ou None,");
            Line("# nós presos ao do apoio por equalDOF ou rigidLink, elemento do apoio inclinado ou None). A reação é a força do nó nos graus");
            Line("# fixos mais a dos nós presos e a das molas (a do nó do terreno); no apoio inclinado, o equilíbrio do nó.");
            Line("APOIOS = {");
            foreach (var (id, tag, fixes, ground, attached, penalty) in SupportTable())
            {
                Line($"    {id}: ({tag}, [{string.Join(", ", fixes.Select(x => x ? 1 : 0))}], {(ground is { } g ? g.ToString(CultureInfo.InvariantCulture) : "None")}, [{string.Join(", ", attached.Select(x => x.Mask is { } m ? $"({x.Tag}, [{string.Join(", ", m)}], {Py(x.Arm)})" : $"{x.Tag}"))}], {(penalty is { } p ? p.ToString(CultureInfo.InvariantCulture) : "None")}),");
            }

            Line("}");
            Line("# Barras: número do Reação -> (identificador, tipo, eixos locais x, y, z do Reação, trecho rígido inicial, final).");
            Line("BARRAS = {");
            foreach (var (id, tag, truss, axes, start, end, last, springs) in MemberTable())
            {
                Line(truss
                    ? $"    {id}: ({tag}, 'trelica', {(axes is null ? "None" : $"[{string.Join(", ", axes.Select(r => $"[{string.Join(", ", r.Select(F))}]"))}]")}, None, None),"
                    : $"    {id}: ({(springs is { } sp ? $"({tag}, {last}, {sp[0]}, {sp[^1]})" : last == tag ? $"{tag}" : $"({tag}, {last})")}, 'portico', [{string.Join(", ", axes!.Select(r => $"[{string.Join(", ", r.Select(F))}]"))}], [{string.Join(", ", start!.Select(F))}], [{string.Join(", ", end!.Select(F))}]),");
            }

            Line("}");
            Line("# Massa das barras em cada análise modal: índice -> (massa do material entra, massa consistente).");
            Line($"MASSA = {{{string.Join(", ", MassTable().Select(x => $"{x.Index}: ({Py(x.Material)}, {Py(x.Consistent)})"))}}}");
            Line("# Forças de engastamento das cargas levadas aos nós (eixos locais), somadas às pontas das barras no resultado.");
            Line($"ENGASTAMENTO = {{{string.Join(", ", FixedEndTable().Select(x => $"{x.Index}: {{{string.Join(", ", x.Members.Select(b => $"'{b.Member}': [{string.Join(", ", b.Forces.Select(F))}]"))}}}"))}}}");
            Line("# Cascas da flambagem: (nós, coordenadas, seção, normal z, w, r), com rotação no plano = soma de w·u e giro do nó r.");
            Line("CASCAS = [");
            foreach (var s in BucklingShellTable())
            {
                string V(double[] v) => $"({string.Join(", ", v.Select(F))})";
                string M(double[][] m) => $"({string.Join(", ", m.Select(V))})";
                Line($"    (({string.Join(", ", s.Nodes)}), {M(s.Points)}, {V(s.Section)}, {V(s.Z)}, {M(s.W)}, {M(s.R)}),");
            }

            Line("]");
            Line("# Nós das cascas da flambagem presos a corpo rígido: nó -> (mestre, posição a partir do mestre).");
            Line($"MESTRES = {{{string.Join(", ", RigidShellTable().Select(r => $"{r.Slave}: ({r.Master}, {string.Join(", ", r.Arm.Select(F))})"))}}}");
            Line("# Barras de um só sentido cujo estado o script acha: número -> (identificador, 1 só tração ou -1 só compressão), e os pares de contraventamento.");
            Line($"UNILATERAIS = {{{string.Join(", ", OneSidedTable().Select(x => $"{x.Member}: ({x.Tag}, {x.Sense})"))}}}");
            Line($"PARES = [{string.Join(", ", _model.BracingPairs.Select(x => $"({x.MemberA}, {x.MemberB})"))}]");
            Line("ESTADO = {}");
            Line("# Base elástica de um só sentido: casca -> (nós, normal que se afasta da base); DESCOLADAS, as que saíram da base no caso.");
            Line($"BASES = {{{string.Join(", ", OneSidedBases().Select(x => $"{x.Shell}: (({string.Join(", ", x.Nodes)}), ({string.Join(", ", x.Away.Select(F))}))"))}}}");
            Line("DESCOLADAS = set()");
            Line("# Tolerância do incremento de deslocamento: 1e-12 do tamanho do modelo.");
            Line($"TOLERANCIA = {F(1e-12 * ModelSize())}");
            Line(_lagrange ? "RESTRICOES = 'Lagrange'" : "RESTRICOES = 'Transformation'");
            Line("# Análises de vários passos: a transformação acumula errado o nó mestre com apoio parcial.");
            Line(PartlyFixedMaster(model) || _lagrange ? "RESTRICOES_PASSOS = 'Lagrange'" : "RESTRICOES_PASSOS = 'Transformation'");
            Line();
            w.Append(PythonRuntime);
            Line();
            Line("def modelo(transformacao, massa, soltos):");
            Line("    \"\"\"Monta o modelo. transformacao: 'Linear' ou 'PDelta'; massa: índice da análise modal ou None;");
            Line("    soltos: pares (nó, grau) com deslocamento imposto no caso de carga, que não recebem fix.\"\"\"");
            Body(model);
            foreach (var (i, (body, released)) in loads.OrderBy(l => l.Key))
            {
                Line();
                Line();
                Line($"def carga_{i}():");
                Line($"    \"\"\"Caso de carga {Comment(CaseName(_analyses[i]))}.\"\"\"");
                Body(body);
                Line();
                Line();
                Line($"RECALQUES_{i} = {{{string.Join(", ", released.Select(r => $"({r.Tag}, {r.Dof})"))}}}");
            }

            foreach (var (i, body) in masses.OrderBy(m => m.Key))
            {
                Line();
                Line();
                Line($"def massas_{i}():");
                Line("    \"\"\"Massas concentradas nos nós desta análise modal.\"\"\"");
                Body(body);
            }

            Line();
            Line();
            Line("ANALISES = [");
            for (var i = 0; i < _analyses.Count; i++)
            {
                switch (_analyses[i])
                {
                    case StaticAnalysis s:
                        Line($"    lambda: _estatica({i}, {Text(s.Name)}, {Py(s.SecondOrder)}, carga_{i}, RECALQUES_{i}),");
                        break;
                    case LargeDisplacementRequest ld:
                        Line($"    lambda: _grandes({i}, {Text(ld.Name)}, {ld.Steps}, carga_{i}, RECALQUES_{i}),");
                        break;
                    case TimeHistoryRequest th:
                    {
                        var h = th.History;
                        string Series(TimeFunction? f) => f is null ? "None"
                            : $"([{string.Join(", ", SeriesTimes(f, h).Select(F))}], [{string.Join(", ", SeriesValues(f).Select(F))}])";
                        // Carga sem função: fator 1 a partir de t = 0 (bloqueado acima, porque é um degrau em t = 0).
                        var load = h.Load is null ? "None" : $"carga_{i}";
                        var released = h.Load is null ? "()" : $"RECALQUES_{i}";
                        Line($"    lambda: _historico({i}, {Text(th.Name)}, massas_{i}, {load}, {released}, {Series(h.LoadFunction)}, {Series(h.GroundAcceleration)}, {(int)h.GroundDirection + 1}, {F(h.TimeStep)}, {TimeHistorySteps(h)}, {F(h.MassProportional)}, {F(h.StiffnessProportional)}),");
                        break;
                    }

                    case SpectrumRequest sr:
                        var (periods, accelerations) = SpectrumPoints(sr.Spectrum);
                        Line($"    lambda: _espectro({i}, {Text(sr.Name)}, {sr.Modes}, massas_{i}, [{string.Join(", ", periods.Select(F))}], [{string.Join(", ", accelerations.Select(F))}], {F(sr.Spectrum.Scale)}, {(int)sr.Direction + 1}),");
                        break;
                    case ModalRequest m:
                        Line($"    lambda: _modal({i}, {Text(m.Name)}, {m.Modes}, massas_{i}),");
                        break;
                    case BucklingRequest b:
                        Line($"    lambda: _flambagem({i}, {Text(b.Name)}, {b.Modes}, carga_{i}, RECALQUES_{i}),");
                        break;
                }
            }

            Line("]");
            Line();
            Line("_executa()");
            // O texto fixo vem com as quebras do arquivo-fonte, que no Windows podem ser CRLF.
            return w.Replace("\r\n", "\n").ToString();
        }

        private static string RenderPython(Stmt s) => s switch
        {
            Cmd c => (c.When is { } when ? $"if {when.Py}: " : string.Empty) + $"ops.{c.Name}({string.Join(", ", c.Args.Select(a => a.Py))})" + (c.Note is null ? string.Empty : "  # " + c.Note),
            FixStmt f => $"_fixa({f.Tag}, [{string.Join(", ", f.Mask.Select(x => x ? 1 : 0))}], soltos)",
            Remark r => "# " + r.Text,
            _ => throw new InvalidOperationException(),
        };

        // ------------------------------------------------------------------------------------------------------------
        // Tcl (executável do OpenSees)

        private string WriteTcl(List<Stmt> model, Dictionary<int, (List<Stmt> Body, List<(int Tag, int Dof)> Released)> loads, Dictionary<int, List<Stmt>> masses)
        {
            var w = new StringBuilder();
            void Line(string text = "") => w.Append(text).Append('\n');
            void Body(IEnumerable<Stmt> statements)
            {
                foreach (var s in statements)
                {
                    Line("    " + RenderTcl(s));
                }
            }

            Line($"# Script Tcl do OpenSees gerado pelo Reação (ponte OpenSees, formato {FormatVersion}).");
            Line("# Não edite: é gerado de novo a cada análise. Tabela de correspondência: docs/opensees/correspondencia.md.");
            Line(Header("#"));
            Line("# Unidades: as do modelo (o Reação não converte). Eixos globais e locais iguais aos do Reação.");
            Line("# O OpenSees é um programa externo, com licença própria da Universidade da Califórnia:");
            Line("# https://opensees.berkeley.edu/OpenSees/copyright.php");
            Line();
            Line("set SAIDA [expr {[info exists argv] && [llength $argv] > 0 ? [lindex $argv 0] : \"resultado.json\"}]");
            Line();
            Line("# Número do Reação -> {identificador no OpenSees, graus de liberdade}.");
            Line($"set NOS [dict create {string.Join(" ", _nodes.Select(n => $"{n.Id} {{{_nodeTag[n.Id]} {Ndf(n.Id)}}}"))}]");
            Line("# Apoios: nó do Reação -> {nó no OpenSees, graus fixos, terreno das molas ou -1, nós presos, elemento do apoio inclinado ou -1}.");
            Line("set APOIOS [dict create]");
            foreach (var (id, tag, fixes, ground, attached, penalty) in SupportTable())
            {
                Line($"dict set APOIOS {id} {{{tag} {{{string.Join(" ", fixes.Select(x => x ? 1 : 0))}}} {ground ?? -1} {{{string.Join(" ", attached.Select(x => x.Mask is { } m ? $"{{{x.Tag} {{{string.Join(" ", m)}}} {(x.Arm ? 1 : 0)}}}" : $"{x.Tag}"))}}} {penalty ?? -1}}}");
            }

            Line("# Barras: número do Reação -> {identificador, tipo, eixos locais x, y, z do Reação, trecho rígido inicial, final}.");
            Line("set BARRAS [dict create]");
            foreach (var (id, tag, truss, axes, start, end, last, springs) in MemberTable())
            {
                Line(truss
                    ? $"dict set BARRAS {id} {{{tag} trelica {{{(axes is null ? string.Empty : string.Join(" ", axes.Select(r => $"{{{string.Join(" ", r.Select(F))}}}")))}}} {{}} {{}}}}"
                    : $"dict set BARRAS {id} {{{(springs is { } sp ? $"{{{tag} {last} {sp[0]} {sp[^1]}}}" : last == tag ? $"{tag}" : $"{{{tag} {last}}}")} portico {{{string.Join(" ", axes!.Select(r => $"{{{string.Join(" ", r.Select(F))}}}"))}}} {{{string.Join(" ", start!.Select(F))}}} {{{string.Join(" ", end!.Select(F))}}}}}");
            }

            Line("# Massa das barras em cada análise modal: índice -> {massa do material entra, massa consistente}.");
            Line($"set MASSA [dict create {string.Join(" ", MassTable().Select(x => $"{x.Index} {{{(x.Material ? 1 : 0)} {(x.Consistent ? 1 : 0)}}}"))}]");
            Line("# Forças de engastamento das cargas levadas aos nós (eixos locais), somadas às pontas das barras no resultado.");
            Line($"set ENGASTAMENTO [dict create {string.Join(" ", FixedEndTable().Select(x => $"{x.Index} {{{string.Join(" ", x.Members.Select(b => $"{b.Member} {{{string.Join(" ", b.Forces.Select(F))}}}"))}}}"))}]");
            Line("# Cascas da flambagem: {nós, coordenadas, {E nu t}, normal z, w, r}, com rotação no plano = soma de w·u e giro do nó r.");
            Line("set CASCAS {");
            foreach (var s in BucklingShellTable())
            {
                string V(double[] v) => $"{{{string.Join(" ", v.Select(F))}}}";
                string M(double[][] m) => $"{{{string.Join(" ", m.Select(V))}}}";
                Line($"    {{{{{string.Join(" ", s.Nodes)}}} {M(s.Points)} {V(s.Section)} {V(s.Z)} {M(s.W)} {M(s.R)}}}");
            }

            Line("}");
            Line("# Nós das cascas da flambagem presos a corpo rígido: nó -> {mestre, posição a partir do mestre}.");
            Line($"set MESTRES [dict create {string.Join(" ", RigidShellTable().Select(r => $"{r.Slave} {{{r.Master} {string.Join(" ", r.Arm.Select(F))}}}"))}]");
            Line("# Barras de um só sentido cujo estado o script acha: número -> {identificador, 1 só tração ou -1 só compressão}, e os pares de contraventamento.");
            Line($"set UNILATERAIS [dict create {string.Join(" ", OneSidedTable().Select(x => $"{x.Member} {{{x.Tag} {x.Sense}}}"))}]");
            Line($"set PARES {{{string.Join(" ", _model.BracingPairs.Select(x => $"{{{x.MemberA} {x.MemberB}}}"))}}}");
            Line("set ESTADO [dict create]");
            Line("# Base elástica de um só sentido: casca -> {nós, normal que se afasta da base}; DESCOLADAS, as que saíram da base no caso.");
            Line($"set BASES [dict create {string.Join(" ", OneSidedBases().Select(x => $"{x.Shell} {{{{{string.Join(" ", x.Nodes)}}} {{{string.Join(" ", x.Away.Select(F))}}}}}"))}]");
            Line("set DESCOLADAS {}");
            Line("# Tolerância do incremento de deslocamento: 1e-12 do tamanho do modelo.");
            Line($"set TOLERANCIA {F(1e-12 * ModelSize())}");
            Line(_lagrange ? "set RESTRICOES Lagrange" : "set RESTRICOES Transformation");
            Line("# Análises de vários passos: a transformação acumula errado o nó mestre com apoio parcial.");
            Line(PartlyFixedMaster(model) || _lagrange ? "set RESTRICOES_PASSOS Lagrange" : "set RESTRICOES_PASSOS Transformation");
            Line();
            w.Append(TclRuntime);
            Line();
            Line("# Monta o modelo. transformacao: Linear ou PDelta; massa: índice da análise modal ou -1;");
            Line("# soltos: pares {nó grau} com deslocamento imposto no caso de carga, que não recebem fix.");
            Line("proc modelo {transformacao massa soltos} {");
            Body(model);
            Line("}");
            foreach (var (i, (body, released)) in loads.OrderBy(l => l.Key))
            {
                Line();
                Line($"# Caso de carga {TclComment(CaseName(_analyses[i]))}.");
                Line($"proc carga_{i} {{}} {{");
                Body(body);
                Line("}");
                Line($"set RECALQUES_{i} [list {string.Join(" ", released.Select(r => $"{{{r.Tag} {r.Dof}}}"))}]");
            }

            foreach (var (i, body) in masses.OrderBy(m => m.Key))
            {
                Line();
                Line("# Massas concentradas nos nós desta análise modal.");
                Line($"proc massas_{i} {{}} {{");
                Body(body);
                Line("}");
            }

            Line();
            Line("set ANALISES [list]");
            for (var i = 0; i < _analyses.Count; i++)
            {
                switch (_analyses[i])
                {
                    case StaticAnalysis s:
                        Line($"lappend ANALISES [list estatica {i} {TclText(s.Name)} {(s.SecondOrder ? 1 : 0)} carga_{i} $RECALQUES_{i}]");
                        break;
                    case LargeDisplacementRequest ld:
                        Line($"lappend ANALISES [list grandes {i} {TclText(ld.Name)} {ld.Steps} carga_{i} $RECALQUES_{i}]");
                        break;
                    case TimeHistoryRequest th:
                    {
                        var h = th.History;
                        string Series(TimeFunction? f) => f is null ? "{}"
                            : $"{{{{{string.Join(" ", SeriesTimes(f, h).Select(F))}}} {{{string.Join(" ", SeriesValues(f).Select(F))}}}}}";
                        var load = h.Load is null ? "{} {}" : $"carga_{i} $RECALQUES_{i}";
                        Line($"lappend ANALISES [list historico {i} {TclText(th.Name)} massas_{i} {load} {Series(h.LoadFunction)} {Series(h.GroundAcceleration)} {(int)h.GroundDirection + 1} {F(h.TimeStep)} {TimeHistorySteps(h)} {F(h.MassProportional)} {F(h.StiffnessProportional)}]");
                        break;
                    }

                    case SpectrumRequest sr:
                        var (periods, accelerations) = SpectrumPoints(sr.Spectrum);
                        Line($"lappend ANALISES [list espectro {i} {TclText(sr.Name)} {sr.Modes} massas_{i} {{{string.Join(" ", periods.Select(F))}}} {{{string.Join(" ", accelerations.Select(F))}}} {F(sr.Spectrum.Scale)} {(int)sr.Direction + 1}]");
                        break;
                    case ModalRequest m:
                        Line($"lappend ANALISES [list modal {i} {TclText(m.Name)} {m.Modes} massas_{i}]");
                        break;
                    case BucklingRequest b:
                        Line($"lappend ANALISES [list flambagem {i} {TclText(b.Name)} {b.Modes} carga_{i} $RECALQUES_{i}]");
                        break;
                }
            }

            Line();
            Line("executa");
            // O texto fixo vem com as quebras do arquivo-fonte, que no Windows podem ser CRLF.
            return w.Replace("\r\n", "\n").ToString();
        }

        private static string RenderTcl(Stmt s) => s switch
        {
            Cmd { When: { } when } c => "if {" + when.Tcl + "} { " + RenderTcl(c with { When = null, Note = null }) + " }" + (c.Note is null ? string.Empty : " ;# " + TclComment(c.Note)),
            Cmd c => $"{c.Name} {string.Join(" ", c.Args.Select(a => a.Tcl))}".TrimEnd() + (c.Note is null ? string.Empty : " ;# " + TclComment(c.Note)),
            FixStmt f => $"fixa {f.Tag} {{{string.Join(" ", f.Mask.Select(x => x ? 1 : 0))}}} $soltos",
            Remark r => "# " + TclComment(r.Text),
            _ => throw new InvalidOperationException(),
        };

        // ------------------------------------------------------------------------------------------------------------
        // Tabelas comuns às duas linguagens.

        /// <summary>Número de passos como no Reação (a duração é múltipla do passo, conferido no planejamento).</summary>
        private static int TimeHistorySteps(TimeHistoryOptions h) => (int)Math.Round(h.Duration / h.TimeStep);

        // O tempo do OpenSees é somado passo a passo e passa do último ponto por arredondamento (a série daria 0 no
        // último passo): o último valor é repetido um milionésimo de passo depois.
        private static IEnumerable<double> SeriesTimes(TimeFunction f, TimeHistoryOptions h) => f.Times.Append(f.Times[^1] + 1e-6 * h.TimeStep);

        private static IEnumerable<double> SeriesValues(TimeFunction f) => f.Values.Append(f.Values[^1]);

        /// <summary>
        /// Pontos do espectro com o primeiro valor repetido em T = 0 e o último um milhão de segundos depois: constante
        /// fora dos pontos, como no Reação. O '-useLast' não serve: o OpenSees 3.8 o ignora na série com '-time' e
        /// '-values', e o modo de período maior que o último ponto ficaria com resposta nula.
        /// </summary>
        private static (IEnumerable<double> Periods, IEnumerable<double> Accelerations) SpectrumPoints(ResponseSpectrum s)
        {
            var periods = s.Periods.Append(s.Periods[^1] + 1e6);
            var accelerations = s.Accelerations.Append(s.Accelerations[^1]);
            return s.Periods[0] > 0 ? (periods.Prepend(0.0), accelerations.Prepend(s.Accelerations[0])) : (periods, accelerations);
        }

        private static string CaseName(EngineAnalysis analysis) => analysis switch
        {
            TimeHistoryRequest t when t.History.Load is { } l => l.Name,
            LargeDisplacementRequest l => l.LoadCase.Name,
            StaticAnalysis s => s.LoadCase.Name,
            BucklingRequest b => b.LoadCase.Name,
            _ => analysis.Name,
        };

        /// <summary>
        /// Apoios: nó, graus fixos, terreno das molas e nós presos ao nó do apoio por <c>equalDOF</c> ou <c>rigidLink</c> (nó
        /// duplicado de rótula, nó de três graus do sólido, fim de trecho rígido), cuja força também chega ao apoio; no apoio inclinado, o elemento de
        /// penalidade, tirado antes de a reação ser calculada pelo equilíbrio do nó (a força da mola de penalidade, k·δ
        /// com δ minúsculo, perde algarismos).
        /// </summary>
        private IEnumerable<(int Id, int Tag, bool[] Fixes, int? Ground, (int Tag, int[]? Mask, bool Arm)[] Attached, int? Penalty)> SupportTable()
        {
            foreach (var s in _model.Supports.OrderBy(s => s.Node.Id))
            {
                var id = s.Node.Id;
                var attached = _detachedNodes.Where(d => d.Node == id).Select(d => d.Tag)
                    .Concat(_linkedNodes.Where(l => l.Node == id).Select(l => l.Tag))
                    .Concat(_solidTwin.TryGetValue(id, out var twin) ? new[] { twin } : Array.Empty<int>())
                    .Select(t => (t, (int[]?)null, true))
                    .Concat(Dependents(id)).ToArray();
                if (_inclined.ContainsKey(id))
                {
                    yield return (id, _nodeTag[id], Enumerable.Repeat(true, 6).ToArray(), null, attached, _groundElement[id]);
                    continue;
                }

                yield return (id, _nodeTag[id], s.Fixes.ToArray(), _ground.TryGetValue(id, out var g) ? g : null, attached, null);
            }
        }

        /// <summary>
        /// Nós que dependem do nó do apoio por uma restrição do modelo, com os graus ligados: a força deles também chega ao
        /// apoio, e a <c>nodeReaction</c> do mestre não a inclui. Igualdade de graus não tem braço.
        /// </summary>
        private IEnumerable<(int Tag, int[]? Mask, bool Arm)> Dependents(int master)
        {
            IEnumerable<(int, int[]?, bool)> Of(IReadOnlyList<Node> nodes, int[]? mask, bool arm) =>
                nodes.Count > 0 && nodes[0].Id == master ? nodes.Skip(1).Select(n => (_nodeTag[n.Id], mask, arm)) : [];
            return _model.RigidBodies.SelectMany(b => Of(b.Nodes, null, true))
                .Concat(_model.Diaphragms.SelectMany(d => _plane ? Of(d.Nodes, [1, 0, 0, 0, 0, 0], false) : Of(d.Nodes, [1, 1, 0, 0, 0, 1], true)))
                .Concat(_model.EqualConstraints.SelectMany(c => Of(c.Nodes, c.Dofs.Select((on, i) => on && !(_plane && i is 1 or 3 or 5) ? 1 : 0).ToArray(), false)));
        }

        private IEnumerable<(int Id, int Tag, bool Truss, double[][]? Axes, double[]? Start, double[]? End, int Last, int[]? Springs)> MemberTable()
        {
            foreach (var p in _plans)
            {
                var r = p.Member.LocalAxes();
                var axes = Enumerable.Range(0, 3).Select(i => new[] { Clean(r[i, 0]), Clean(r[i, 1]), Clean(r[i, 2]) }).ToArray();
                if (p.Kind == ElementKind.Truss)
                {
                    // A de um só sentido leva os eixos: na 2ª ordem é dispBeamColumn, com a cortante do P-Δ nas pontas.
                    yield return (p.Member.Id, p.Tag, true, p.AxialLimit == AxialLimit.None ? null : axes, null, null, p.Tag, null);
                    continue;
                }

                // Com o trecho rígido por nó (massa consistente), o elemento já está no fim do trecho.
                var a = p.OffsetStart is null ? p.Member.OffsetAtStart : Vector3.Zero;
                var b = p.OffsetEnd is null ? p.Member.OffsetAtEnd : Vector3.Zero;
                yield return (p.Member.Id, p.Tag, false, axes, new[] { a.X, a.Y, a.Z }, new[] { b.X, b.Y, b.Z }, p.Chain?[^1].Element ?? p.Foundation?.Elements[^1] ?? p.Tag, p.Foundation?.Springs);
            }
        }

        private IEnumerable<(int Index, bool Material, bool Consistent)> MassTable() =>
            _analyses.Select((a, i) => (Analysis: a, Index: i))
                .Where(x => x.Analysis is ModalRequest)
                .Select(x =>
                {
                    var o = ((ModalRequest)x.Analysis).Options ?? new ModalOptions();
                    // No histórico no tempo a massa das barras vai aos nós (MassBody), e os elementos ficam sem massa.
                    return (x.Index, o.MaterialMass && x.Analysis is not TimeHistoryRequest, o.Mass == MassFormulation.Consistent);
                });
    }
}
