using System.Text.Json;
using System.Text.Json.Serialization;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Core.IO;

/// <summary>
/// Arquivo de modelo do Reação (extensão <c>.reacao</c>): JSON em UTF-8 com o modelo completo — nós, materiais,
/// seções, barras, apoios, cascas, diafragmas e casos de carga. Não guarda resultados (são recalculados) nem
/// unidades (o núcleo trabalha com unidades consistentes; a interface grava as suas preferências à parte).
/// O campo <c>format</c> é a versão do formato: um arquivo de versão mais nova que a do programa é recusado.
/// <para>
/// Versão 2 (ADR 0040): natureza, ocorrência e classes de cada caso de carga, casos de imperfeição, grupos de
/// cargas, tipo e descrição das combinações e critérios de projeto. Arquivos da versão 1 são lidos e migrados na
/// memória; a gravação é sempre na versão atual. Use <see cref="FromJson(string, out FileMigration?)"/> para saber
/// o que a migração fez.
/// </para>
/// <para>
/// Versão 3 (ADR 0046): eixos estruturais e níveis com nome (só referência de desenho) e, em cada seção, o eixo
/// que ficou no y local e o perfil de catálogo de origem. Arquivos das versões 1 e 2 são migrados na memória.
/// </para>
/// <para>
/// Versão 4 (ADR 0047): dados gerais do projeto (<c>project</c>). Arquivos anteriores são migrados; o bloco
/// provisório <c>projeto</c> que a interface gravava até então (ADR 0021) é lido, passa para os dados do projeto e
/// some na próxima gravação.
/// </para>
/// <para>
/// Versão 5 (ADR 0048): motor oficial da análise (<c>analysis.engine</c>: <c>reacao</c>, <c>opensees</c> ou
/// <c>comparacao</c>), omitido quando é o padrão. Arquivos anteriores ficam com o motor do Reação.
/// </para>
/// </summary>
public static class ModelFile
{
    /// <summary>Versão atual do formato.</summary>
    public const int FormatVersion = 6;

    /// <summary>Extensão dos arquivos de modelo.</summary>
    public const string Extension = ".reacao";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void Save(StructuralModel model, string path) => File.WriteAllText(path, ToJson(model));

    public static StructuralModel Load(string path) => FromJson(File.ReadAllText(path));

    /// <summary>Lê o arquivo e informa a migração feita, se o arquivo era de versão anterior.</summary>
    public static StructuralModel Load(string path, out FileMigration? migration) => FromJson(File.ReadAllText(path), out migration);

    /// <summary>Modelo em texto JSON.</summary>
    public static string ToJson(StructuralModel model)
    {
        var materials = new List<Material>();
        var sections = new List<Section>();
        int Index<T>(List<T> list, T item) where T : class
        {
            var i = list.FindIndex(x => ReferenceEquals(x, item) || x.Equals(item));
            if (i < 0)
            {
                list.Add(item);
                i = list.Count - 1;
            }

            return i;
        }

        static double?[] Connection(EndConnection c) =>
            c.Stiffnesses.Select(k => double.IsPositiveInfinity(k) ? (double?)null : k).ToArray();
        static double[]? Vector(Vector3 v) => v.IsZero ? null : new[] { v.X, v.Y, v.Z };
        static double[] Full(Vector3 v) => new[] { v.X, v.Y, v.Z };

        var file = new FileDto
        {
            Format = FormatVersion,
            Space = model.Space,
            Nodes = model.Nodes.OrderBy(n => n.Id).Select(n => new NodeDto(n.Id, n.X, n.Y, n.Z)).ToList(),
            Members = model.Members.OrderBy(m => m.Id).Select(m => new MemberDto
            {
                Id = m.Id,
                Start = m.Start.Id,
                End = m.End.Id,
                Section = Index(sections, m.Section),
                Material = Index(materials, m.Material),
                Behavior = m.Behavior,
                RollAngle = m.RollAngle,
                ConnectionAtStart = m.ConnectionAtStart == EndConnection.Rigid ? null : Connection(m.ConnectionAtStart),
                ConnectionAtEnd = m.ConnectionAtEnd == EndConnection.Rigid ? null : Connection(m.ConnectionAtEnd),
                OffsetAtStart = Vector(m.OffsetAtStart),
                OffsetAtEnd = Vector(m.OffsetAtEnd),
                WarpingRestraint = m.WarpingRestraint,
                SectionAtEnd = m.SectionAtEnd is null ? null : Index(sections, m.SectionAtEnd),
                InertiaVariation = m.InertiaVariation,
                AxialLimit = m.AxialLimit,
                Foundation = m.Foundation,
                Modifiers = m.Modifiers,
            }).ToList(),
            Supports = model.Supports.OrderBy(s => s.Node.Id).Select(s => new SupportDto
            {
                Node = s.Node.Id,
                Fixes = s.Fixes.ToArray(),
                Springs = s.Springs.Any(k => k != 0) ? s.Springs.ToArray() : null,
                Axes = s.Axes?.Cast<double>().ToArray(),
            }).ToList(),
            Shells = model.Shells.OrderBy(s => s.Id).Select(s => new ShellDto
            {
                Id = s.Id,
                Nodes = s.Nodes.Select(n => n.Id).ToArray(),
                Thickness = s.Thickness,
                Material = Index(materials, s.Material),
                ThinPlate = s.ThinPlate,
                BendingThickness = s.BendingThickness,
                Modifiers = s.Modifiers,
                FoundationModulus = s.FoundationModulus,
                FoundationContact = s.FoundationContact,
                Orthotropy = s.Orthotropy,
                MaterialDirection = s.MaterialDirection is { } d ? Full(d) : null,
            }).ToList(),
            Solids = model.Solids.OrderBy(x => x.Id)
                .Select(x => new SolidDto(x.Id, x.Nodes.Select(n => n.Id).ToArray(), Index(materials, x.Material))).ToList(),
            Diaphragms = model.Diaphragms.Select(d => new DiaphragmDto(d.Name, d.Nodes.Select(n => n.Id).ToArray())).ToList(),
            RigidBodies = model.RigidBodies.Select(d => new DiaphragmDto(d.Name, d.Nodes.Select(n => n.Id).ToArray())).ToList(),
            EqualConstraints = model.EqualConstraints
                .Select(d => new EqualDto(d.Name, d.Nodes.Select(n => n.Id).ToArray(), d.Dofs.ToArray())).ToList(),
            Combinations = model.Combinations.Select(c => new CombinationDto(
                c.Name,
                c.Terms.Select(t => new TermDto(IndexOfCase(model, t.Case, c.Name), t.Factor)).ToArray(),
                c.Kind,
                c.Description)).ToList(),
            Project = model.Project.IsEmpty ? null : new ProjectDto
            {
                Work = model.Project.Work,
                Client = model.Project.Client,
                Location = model.Project.Location,
                Engineer = model.Project.Engineer,
                Registration = model.Project.Registration,
                Revision = model.Project.Revision,
                Date = model.Project.Date,
                Description = model.Project.Description,
            },
            Analysis = model.Analysis.IsDefault ? null : new AnalysisDto { Engine = AnalysisSettings.Code(model.Analysis.Engine) },
            GridAxes = model.GridAxes.Count == 0
                ? null
                : model.GridAxes.Select(a => new GridAxisDto(a.Name, a.StartX, a.StartY, a.EndX, a.EndY, a.MinZ, a.MaxZ)).ToList(),
            Levels = model.Levels.Count == 0 ? null : model.Levels.ToList(),
            Layers = model.Layers.Count == 0 ? null : model.Layers.Select(l => LayerDto.From(model, l)).ToList(),
            LoadGroups = model.LoadGroups.Select(g => new GroupDto(
                g.Name, g.Relation, g.Cases.Select(c => IndexOfCase(model, c, g.Name)).ToArray())).ToList(),
            Criteria = model.Criteria is { } criteria
                ? new CriteriaDto
                {
                    Code = criteria.Code,
                    Level = criteria.Level,
                    Options = new SortedDictionary<string, string>(criteria.Options, StringComparer.Ordinal),
                    Overrides = criteria.Overrides.ToList(),
                }
                : null,
            LoadCases = model.LoadCases.Select(lc => new LoadCaseDto
            {
                Name = lc.Name,
                Description = string.IsNullOrEmpty(lc.Description) ? null : lc.Description,
                IncludeSelfWeight = lc.IncludeSelfWeight,
                SelfWeightFactor = lc.SelfWeightFactor,
                Nature = lc.Nature,
                Occurrence = lc.Occurrence,
                GammaClass = lc.GammaClass,
                PsiClass = lc.PsiClass,
                Imperfection = lc.Imperfection is { } imp
                    ? new ImperfectionDto(IndexOfCase(model, imp.Source, lc.Name), imp.Direction, imp.Angle)
                    : null,
                NodalLoads = lc.NodalLoads.Select(l => new NodalDto(l.Node.Id, new[] { l.Fx, l.Fy, l.Fz, l.Mx, l.My, l.Mz })).ToList(),
                UniformLoads = lc.UniformLoads.Select(l => new UniformDto(l.Member.Id, l.Direction, l.Value, l.Projected)).ToList(),
                DistributedLoads = lc.DistributedLoads
                    .Select(l => new DistributedDto(l.Member.Id, l.Direction, l.StartValue, l.EndValue, l.StartPosition, l.EndPosition, l.Projected)).ToList(),
                PointLoads = lc.PointLoads.Select(l => new PointDto(l.Member.Id, l.Direction, l.Value, l.Position)).ToList(),
                PointMoments = lc.PointMoments.Select(l => new PointDto(l.Member.Id, l.Direction, l.Value, l.Position)).ToList(),
                DistributedMoments = lc.DistributedMoments
                    .Select(l => new DistributedDto(l.Member.Id, l.Direction, l.StartValue, l.EndValue, l.StartPosition, l.EndPosition, false)).ToList(),
                SupportDisplacements = lc.SupportDisplacements.Select(l => new NodalDto(l.Node.Id, l.Values.ToArray())).ToList(),
                TemperatureLoads = lc.TemperatureLoads
                    .Select(l => new MemberTemperatureDto(l.Member.Id, l.Uniform, l.GradientY, l.GradientZ, l.UniformAtEnd)).ToList(),
                Elongations = lc.Elongations.Select(l => new ElongationDto(l.Member.Id, l.Value)).ToList(),
                ShellPressures = lc.ShellPressures
                    .Select(l => new ShellPressureDto(l.Shell.Id, l.Value, l.Direction, l.NodeValues?.ToArray(), l.Follower)).ToList(),
                ShellTemperatures = lc.ShellTemperatures.Select(l => new ShellTemperatureDto(l.Shell.Id, l.Uniform, l.Gradient)).ToList(),
                ShellPointLoads = lc.ShellPointLoads.Select(l => new ShellPointDto(l.Shell.Id, Full(l.Point), Full(l.Force))).ToList(),
                SolidFaceLoads = lc.SolidFaceLoads.Select(l => new SolidFaceDto(l.Solid.Id, l.Face, Full(l.Traction))).ToList(),
                SolidTemperatures = lc.SolidTemperatures.Select(l => new SolidTemperatureDto(l.Solid.Id, l.Uniform)).ToList(),
                SolidPressures = lc.SolidPressures.Select(l => new SolidPressureDto(l.Solid.Id, l.Face, l.Value, l.Follower)).ToList(),
                ShellEdgeLoads = lc.ShellEdgeLoads
                    .Select(l => new ShellEdgeDto(l.Shell.Id, l.Edge, Full(l.Force), l.ForceAtEnd is { } f ? Full(f) : null)).ToList(),
            }).ToList(),
        };
        file.Materials = materials;
        file.Sections = sections;
        return JsonSerializer.Serialize(file, Options);
    }

    /// <summary>Modelo a partir do texto JSON de um arquivo <c>.reacao</c>.</summary>
    public static StructuralModel FromJson(string json) => FromJson(json, out _);

    /// <summary>
    /// Modelo a partir do texto JSON de um arquivo <c>.reacao</c>. Quando o arquivo é de versão anterior,
    /// <paramref name="migration"/> descreve o que foi convertido; quando já é da versão atual, fica nulo.
    /// </summary>
    public static StructuralModel FromJson(string json, out FileMigration? migration)
    {
        migration = null;
        FileDto? file;
        try
        {
            file = JsonSerializer.Deserialize<FileDto>(json, Options);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"O arquivo não é um modelo do Reação válido: {e.Message}", e);
        }

        if (file is null || file.Format < 1)
        {
            throw new InvalidDataException("O arquivo não é um modelo do Reação (falta a versão do formato).");
        }

        if (file.Format > FormatVersion)
        {
            throw new InvalidDataException(
                $"O arquivo foi gravado por uma versão mais nova do Reação (formato {file.Format}; este programa lê até o formato {FormatVersion}).");
        }

        static Vector3 Vector(double[]? v) => v is null ? Vector3.Zero : new Vector3(v[0], v[1], v[2]);
        static EndConnection Connection(double?[]? c) => c is null
            ? EndConnection.Rigid
            : new EndConnection(
                c[0] ?? double.PositiveInfinity, c[1] ?? double.PositiveInfinity, c[2] ?? double.PositiveInfinity,
                c[3] ?? double.PositiveInfinity, c[4] ?? double.PositiveInfinity, c[5] ?? double.PositiveInfinity);

        try
        {
            var model = new StructuralModel(file.Space);
            foreach (var n in file.Nodes)
            {
                model.AddNode(n.Id, n.X, n.Y, n.Z);
            }

            foreach (var m in file.Members)
            {
                model.AddMember(new Member(
                    m.Id, model.GetNode(m.Start), model.GetNode(m.End), file.Sections[m.Section], file.Materials[m.Material], m.Behavior)
                {
                    RollAngle = m.RollAngle,
                    ConnectionAtStart = Connection(m.ConnectionAtStart),
                    ConnectionAtEnd = Connection(m.ConnectionAtEnd),
                    OffsetAtStart = Vector(m.OffsetAtStart),
                    OffsetAtEnd = Vector(m.OffsetAtEnd),
                    WarpingRestraint = m.WarpingRestraint,
                    SectionAtEnd = m.SectionAtEnd is { } s ? file.Sections[s] : null,
                    InertiaVariation = m.InertiaVariation,
                    AxialLimit = m.AxialLimit,
                    Foundation = m.Foundation,
                    Modifiers = m.Modifiers,
                });
            }

            foreach (var s in file.Supports)
            {
                double[,]? axes = null;
                if (s.Axes is { } a)
                {
                    axes = new double[3, 3];
                    for (var i = 0; i < 9; i++)
                    {
                        axes[i / 3, i % 3] = a[i];
                    }
                }

                model.AddSupport(new Support(model.GetNode(s.Node), s.Fixes, s.Springs) { Axes = axes });
            }

            foreach (var s in file.Shells)
            {
                var n = s.Nodes.Select(model.GetNode).ToArray();
                var material = file.Materials[s.Material];
                var shell = n.Length == 3
                    ? new ShellElement(s.Id, n[0], n[1], n[2], s.Thickness, material)
                    {
                        ThinPlate = s.ThinPlate, BendingThickness = s.BendingThickness, Modifiers = s.Modifiers, FoundationModulus = s.FoundationModulus, FoundationContact = s.FoundationContact,
                        Orthotropy = s.Orthotropy, MaterialDirection = s.MaterialDirection is null ? null : Vector(s.MaterialDirection),
                    }
                    : new ShellElement(s.Id, n[0], n[1], n[2], n[3], s.Thickness, material)
                    {
                        ThinPlate = s.ThinPlate, BendingThickness = s.BendingThickness, Modifiers = s.Modifiers, FoundationModulus = s.FoundationModulus, FoundationContact = s.FoundationContact,
                        Orthotropy = s.Orthotropy, MaterialDirection = s.MaterialDirection is null ? null : Vector(s.MaterialDirection),
                    };
                model.AddShell(shell);
            }

            foreach (var x in file.Solids)
            {
                model.AddSolid(new SolidElement(x.Id, x.Nodes.Select(model.GetNode).ToArray(), file.Materials[x.Material]));
            }

            foreach (var d in file.Diaphragms)
            {
                model.AddDiaphragm(d.Name, d.Nodes.Select(model.GetNode).ToArray());
            }

            foreach (var c in file.LoadCases)
            {
                var lc = new LoadCase(c.Name, c.IncludeSelfWeight)
                {
                    Description = c.Description ?? string.Empty,
                    SelfWeightFactor = c.SelfWeightFactor,
                    Nature = c.Nature,
                    Occurrence = c.Occurrence,
                    GammaClass = c.GammaClass,
                    PsiClass = c.PsiClass,
                };
                foreach (var l in c.NodalLoads)
                {
                    lc.Add(new NodalLoad(model.GetNode(l.Node), l.Values[0], l.Values[1], l.Values[2], l.Values[3], l.Values[4], l.Values[5]));
                }

                foreach (var l in c.UniformLoads)
                {
                    lc.Add(new MemberUniformLoad(model.GetMember(l.Member), l.Direction, l.Value, l.Projected));
                }

                foreach (var l in c.DistributedLoads)
                {
                    lc.Add(new MemberDistributedLoad(
                        model.GetMember(l.Member), l.Direction, l.StartValue, l.EndValue, l.StartPosition, l.EndPosition, l.Projected));
                }

                foreach (var l in c.PointLoads)
                {
                    lc.Add(new MemberPointLoad(model.GetMember(l.Member), l.Direction, l.Value, l.Position));
                }

                foreach (var l in c.PointMoments)
                {
                    lc.Add(new MemberPointMoment(model.GetMember(l.Member), l.Direction, l.Value, l.Position));
                }

                foreach (var l in c.DistributedMoments)
                {
                    lc.Add(new MemberDistributedMoment(
                        model.GetMember(l.Member), l.Direction, l.StartValue, l.EndValue, l.StartPosition, l.EndPosition));
                }

                foreach (var l in c.SupportDisplacements)
                {
                    lc.Add(new SupportDisplacement(
                        model.GetNode(l.Node), l.Values[0], l.Values[1], l.Values[2], l.Values[3], l.Values[4], l.Values[5]));
                }

                foreach (var l in c.TemperatureLoads)
                {
                    lc.Add(new MemberTemperatureLoad(model.GetMember(l.Member), l.Uniform, l.GradientY, l.GradientZ, l.UniformAtEnd));
                }

                foreach (var l in c.Elongations)
                {
                    lc.Add(new MemberElongation(model.GetMember(l.Member), l.Value));
                }

                foreach (var l in c.ShellPressures)
                {
                    lc.Add(new ShellPressure(model.GetShell(l.Shell), l.Value, l.Direction) { NodeValues = l.NodeValues, Follower = l.Follower });
                }

                foreach (var l in c.ShellTemperatures)
                {
                    lc.Add(new ShellTemperature(model.GetShell(l.Shell), l.Uniform, l.Gradient));
                }

                foreach (var l in c.ShellPointLoads)
                {
                    lc.Add(new ShellPointLoad(model.GetShell(l.Shell), Vector(l.Point), Vector(l.Force)));
                }

                foreach (var l in c.ShellEdgeLoads)
                {
                    lc.Add(new ShellEdgeLoad(model.GetShell(l.Shell), l.Edge, Vector(l.Force))
                    {
                        ForceAtEnd = l.ForceAtEnd is null ? null : Vector(l.ForceAtEnd),
                    });
                }

                foreach (var l in c.SolidFaceLoads)
                {
                    lc.Add(new SolidFaceLoad(model.GetSolid(l.Solid), l.Face, Vector(l.Traction)));
                }

                foreach (var l in c.SolidTemperatures)
                {
                    lc.Add(new SolidTemperature(model.GetSolid(l.Solid), l.Uniform));
                }

                foreach (var l in c.SolidPressures)
                {
                    lc.Add(new SolidPressure(model.GetSolid(l.Solid), l.Face, l.Value) { Follower = l.Follower });
                }

                model.AddLoadCase(lc);
            }

            foreach (var d in file.RigidBodies)
            {
                model.AddRigidBody(d.Name, d.Nodes.Select(model.GetNode).ToArray());
            }

            foreach (var d in file.EqualConstraints)
            {
                model.AddEqualConstraint(d.Name, d.Dofs, d.Nodes.Select(model.GetNode).ToArray());
            }

            for (var i = 0; i < file.LoadCases.Count; i++)
            {
                if (file.LoadCases[i].Imperfection is { } imp)
                {
                    if (imp.Source == i)
                    {
                        throw new ArgumentException($"O caso de imperfeição \"{file.LoadCases[i].Name}\" aponta para ele mesmo.");
                    }

                    model.LoadCases[i].Imperfection = new ImperfectionLink(model.LoadCases[imp.Source], imp.Direction, imp.Angle);
                }
            }

            foreach (var c in file.Combinations)
            {
                model.AddCombination(new LoadCombination(c.Name, c.Terms.Select(t => (model.LoadCases[t.Case], t.Factor)).ToList())
                {
                    Kind = c.Kind,
                    Description = c.Description,
                });
            }

            var fromLegacyBlock = false;
            if (file.Project is { } project)
            {
                model.Project = project.ToInfo();
            }
            else if (file.Projeto is { } legacy)
            {
                model.Project = legacy.ToInfo();
                fromLegacyBlock = !model.Project.IsEmpty;
            }

            if (file.Analysis is { } analysis)
            {
                var engine = AnalysisEngine.Reacao;
                if (analysis.Engine is { } code && !AnalysisSettings.TryParse(code, out engine))
                {
                    throw new InvalidDataException(
                        $"Motor de análise \"{code}\" desconhecido (o Reação conhece reacao, opensees e comparacao).");
                }

                model.Analysis = new AnalysisSettings { Engine = engine };
            }

            foreach (var a in file.GridAxes ?? new())
            {
                model.AddGridAxis(new GridAxis(a.Name, a.StartX, a.StartY, a.EndX, a.EndY) { MinZ = a.MinZ, MaxZ = a.MaxZ });
            }

            foreach (var l in file.Levels ?? new())
            {
                model.AddLevel(l);
            }

            foreach (var l in file.Layers ?? new())
            {
                model.AddLayer(new Layer(l.Name, l.Color ?? Layer.DefaultColor, l.Visible ?? true));
                Assign(LayerTarget.Node, l.Nodes);
                Assign(LayerTarget.Member, l.Members);
                Assign(LayerTarget.Shell, l.Shells);
                Assign(LayerTarget.Support, l.Supports);

                void Assign(LayerTarget target, int[]? ids)
                {
                    foreach (var id in ids ?? Array.Empty<int>())
                    {
                        model.SetLayer(target, id, l.Name);
                    }
                }
            }

            foreach (var g in file.LoadGroups)
            {
                model.AddLoadGroup(g.Name, g.Relation, g.Cases.Select(i => model.LoadCases[i]).ToArray());
            }

            if (file.Criteria is { } criteria)
            {
                var target = new ProjectCriteria { Code = criteria.Code, Level = criteria.Level };
                foreach (var (key, value) in criteria.Options)
                {
                    target.Options[key] = value;
                }

                foreach (var o in criteria.Overrides)
                {
                    target.Overrides.Add(o);
                }

                model.Criteria = target;
            }

            if (file.Format < FormatVersion || fromLegacyBlock)
            {
                migration = Migrate(model, file.Format, fromLegacyBlock);
            }

            return model;
        }
        catch (Exception e) when (e is KeyNotFoundException or ArgumentException or IndexOutOfRangeException or NullReferenceException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException($"O arquivo de modelo está inconsistente: {e.Message}", e);
        }
    }

    /// <summary>
    /// Migração de um arquivo antigo para o formato atual, feita no modelo já lido. Da versão 1 para a 2: os casos
    /// não tinham natureza; os que geram peso próprio passam a permanentes (não há outra leitura possível) e os
    /// demais ficam sem natureza, para o usuário classificar. Combinações da versão 1 são todas do usuário. A
    /// análise não muda: natureza e critérios só servem à geração de combinações.
    /// </summary>
    private static FileMigration Migrate(StructuralModel model, int from, bool fromLegacyBlock)
    {
        var notes = new List<string>();
        if (from < 2)
        {
            foreach (var lc in model.LoadCases)
            {
                if (lc.IncludeSelfWeight)
                {
                    lc.Nature = LoadNature.Permanent;
                    notes.Add($"Caso \"{lc.Name}\": inclui peso próprio; classificado como ação permanente.");
                }
                else
                {
                    notes.Add($"Caso \"{lc.Name}\": sem natureza; classifique-o para que entre nas combinações geradas.");
                }
            }

            if (model.Combinations.Count > 0)
            {
                notes.Add($"{model.Combinations.Count} combinação(ões) mantida(s) como combinações do usuário, com os coeficientes originais.");
            }

            notes.Add("Sem critérios de projeto: escolha a norma de ações para gerar as combinações.");
        }

        if (from < 3)
        {
            if (model.Members.Count > 0)
            {
                notes.Add("A orientação dos perfis não era gravada: as seções ficam sem eixo definido no y local (a vista supõe perfil em pé). As inércias e o cálculo não mudam.");
            }

            notes.Add("Sem eixos estruturais nem níveis com nome: crie-os, se quiser, para desenhar e localizar o modelo.");
        }

        if (from < 6 && model.LoadCases.Any(c => c.IncludeSelfWeight))
        {
            notes.Add("Os materiais não tinham tipo (aço, concreto moldado no local, pré-moldado): o coeficiente do peso próprio segue a opção \"estrutura\" dos critérios até você informar o tipo de cada material.");
        }

        if (fromLegacyBlock)
        {
            notes.Add("Os dados gerais do projeto estavam no bloco provisório \"projeto\" e passaram para os dados do projeto do modelo; o bloco sai na próxima gravação.");
        }

        return new FileMigration(Math.Min(from, FormatVersion), FormatVersion, notes);
    }

    private sealed class FileDto
    {
        public string Program { get; set; } = "Reação";
        public int Format { get; set; }
        public ModelSpace Space { get; set; }
        public List<Material> Materials { get; set; } = new();
        public List<Section> Sections { get; set; } = new();
        public List<NodeDto> Nodes { get; set; } = new();
        public List<MemberDto> Members { get; set; } = new();
        public List<SupportDto> Supports { get; set; } = new();
        public List<ShellDto> Shells { get; set; } = new();
        public List<SolidDto> Solids { get; set; } = new();
        public List<DiaphragmDto> Diaphragms { get; set; } = new();
        public List<DiaphragmDto> RigidBodies { get; set; } = new();
        public List<EqualDto> EqualConstraints { get; set; } = new();
        public List<CombinationDto> Combinations { get; set; } = new();
        public List<LoadCaseDto> LoadCases { get; set; } = new();
        public List<GroupDto> LoadGroups { get; set; } = new();
        public ProjectDto? Project { get; set; }

        public AnalysisDto? Analysis { get; set; }

        /// <summary>Bloco provisório da interface (ADR 0021), só lido; nunca gravado.</summary>
        public LegacyProjectDto? Projeto { get; set; }

        public List<GridAxisDto>? GridAxes { get; set; }
        public List<Level>? Levels { get; set; }
        public List<LayerDto>? Layers { get; set; }
        public CriteriaDto? Criteria { get; set; }
    }

    /// <summary>
    /// Camada no arquivo (formato 6): nome, cor, visibilidade e os ids que pertencem a ela. Apoios são indicados pelo
    /// id do nó apoiado. Ids que não existem mais no modelo são descartados na gravação.
    /// </summary>
    private sealed class LayerDto
    {
        public string Name { get; set; } = string.Empty;
        public string? Color { get; set; }
        public bool? Visible { get; set; }
        public int[]? Nodes { get; set; }
        public int[]? Members { get; set; }
        public int[]? Shells { get; set; }
        public int[]? Supports { get; set; }

        public static LayerDto From(StructuralModel model, Layer layer)
        {
            int[]? Ids(LayerTarget target, IEnumerable<int> existing)
            {
                var alive = existing.ToHashSet();
                var ids = model.LayerAssignments
                    .Where(a => a.Key.Target == target && alive.Contains(a.Key.Id)
                        && string.Equals(a.Value, layer.Name, StringComparison.OrdinalIgnoreCase))
                    .Select(a => a.Key.Id).OrderBy(i => i).ToArray();
                return ids.Length == 0 ? null : ids;
            }

            return new LayerDto
            {
                Name = layer.Name,
                Color = layer.Color == Layer.DefaultColor ? null : layer.Color,
                Visible = layer.Visible ? null : false,
                Nodes = Ids(LayerTarget.Node, model.Nodes.Select(n => n.Id)),
                Members = Ids(LayerTarget.Member, model.Members.Select(m => m.Id)),
                Shells = Ids(LayerTarget.Shell, model.Shells.Select(x => x.Id)),
                Supports = Ids(LayerTarget.Support, model.Supports.Select(x => x.Node.Id)),
            };
        }
    }

    private sealed class AnalysisDto
    {
        public string? Engine { get; set; }
    }

    private sealed class ProjectDto
    {
        public string? Work { get; set; }
        public string? Client { get; set; }
        public string? Location { get; set; }
        public string? Engineer { get; set; }
        public string? Registration { get; set; }
        public string? Revision { get; set; }
        public string? Date { get; set; }
        public string? Description { get; set; }

        public ProjectInfo ToInfo() => new()
        {
            Work = Work ?? "", Client = Client ?? "", Location = Location ?? "", Engineer = Engineer ?? "",
            Registration = Registration ?? "", Revision = Revision ?? "", Date = Date ?? "", Description = Description ?? "",
        };
    }

    private sealed class LegacyProjectDto
    {
        public string? Obra { get; set; }
        public string? Cliente { get; set; }
        public string? Local { get; set; }
        public string? Responsavel { get; set; }
        public string? Registro { get; set; }
        public string? Revisao { get; set; }
        public string? Data { get; set; }
        public string? Descricao { get; set; }

        public ProjectInfo ToInfo() => new()
        {
            Work = Obra ?? "", Client = Cliente ?? "", Location = Local ?? "", Engineer = Responsavel ?? "",
            Registration = Registro ?? "", Revision = Revisao ?? "", Date = Data ?? "", Description = Descricao ?? "",
        };
    }

    private sealed record GridAxisDto(string Name, double StartX, double StartY, double EndX, double EndY, double? MinZ, double? MaxZ);

    private sealed record GroupDto(string Name, LoadGroupRelation Relation, int[] Cases);

    private sealed record ImperfectionDto(int Source, LoadDirection Direction, double Angle);

    private sealed class CriteriaDto
    {
        public string Code { get; set; } = string.Empty;
        public CriteriaLevel Level { get; set; }
        public SortedDictionary<string, string> Options { get; set; } = new(StringComparer.Ordinal);
        public List<CoefficientOverride> Overrides { get; set; } = new();
    }

    private sealed record NodeDto(int Id, double X, double Y, double Z);

    private sealed class MemberDto
    {
        public int Id { get; set; }
        public int Start { get; set; }
        public int End { get; set; }
        public int Section { get; set; }
        public int Material { get; set; }
        public MemberBehavior Behavior { get; set; }
        public double RollAngle { get; set; }
        public double?[]? ConnectionAtStart { get; set; }
        public double?[]? ConnectionAtEnd { get; set; }
        public double[]? OffsetAtStart { get; set; }
        public double[]? OffsetAtEnd { get; set; }
        public WarpingRestraint WarpingRestraint { get; set; }
        public int? SectionAtEnd { get; set; }
        public InertiaVariation InertiaVariation { get; set; } = InertiaVariation.Linear;
        public AxialLimit AxialLimit { get; set; }
        public ElasticFoundation? Foundation { get; set; }
        public StiffnessModifiers? Modifiers { get; set; }
    }

    private sealed class SupportDto
    {
        public int Node { get; set; }
        public bool[] Fixes { get; set; } = new bool[6];
        public double[]? Springs { get; set; }
        public double[]? Axes { get; set; }
    }

    private sealed class ShellDto
    {
        public int Id { get; set; }
        public int[] Nodes { get; set; } = Array.Empty<int>();
        public double Thickness { get; set; }
        public int Material { get; set; }
        public bool ThinPlate { get; set; }
        public double? BendingThickness { get; set; }
        public ShellModifiers? Modifiers { get; set; }
        public double FoundationModulus { get; set; }
        public FoundationContact FoundationContact { get; set; }
        public OrthotropicMaterial? Orthotropy { get; set; }
        public double[]? MaterialDirection { get; set; }
    }

    private sealed record DiaphragmDto(string Name, int[] Nodes);

    private sealed record SolidDto(int Id, int[] Nodes, int Material);

    private sealed record SolidFaceDto(int Solid, int Face, double[] Traction);
    private sealed record SolidTemperatureDto(int Solid, double Uniform);
    private sealed record SolidPressureDto(int Solid, int Face, double Value, bool Follower);

    private sealed record EqualDto(string Name, int[] Nodes, bool[] Dofs);

    private sealed record TermDto(int Case, double Factor);

    private sealed record CombinationDto(string Name, TermDto[] Terms, CombinationKind Kind = CombinationKind.User, string? Description = null);

    private static int IndexOfCase(StructuralModel model, LoadCase loadCase, string combination)
    {
        for (var i = 0; i < model.LoadCases.Count; i++)
        {
            if (ReferenceEquals(model.LoadCases[i], loadCase))
            {
                return i;
            }
        }

        throw new InvalidOperationException(
            $"A combinação \"{combination}\" usa o caso \"{loadCase.Name}\", que não está na lista de casos do modelo.").With("COMBINACAO_CASO_AUSENTE", ("combinacao", combination), ("caso", loadCase.Name));
    }

    private sealed class LoadCaseDto
    {
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public bool IncludeSelfWeight { get; set; }
        public double SelfWeightFactor { get; set; } = 1.0;
        public LoadNature Nature { get; set; }
        public LoadOccurrence Occurrence { get; set; }
        public string? GammaClass { get; set; }
        public string? PsiClass { get; set; }
        public ImperfectionDto? Imperfection { get; set; }
        public List<NodalDto> NodalLoads { get; set; } = new();
        public List<UniformDto> UniformLoads { get; set; } = new();
        public List<DistributedDto> DistributedLoads { get; set; } = new();
        public List<PointDto> PointLoads { get; set; } = new();
        public List<PointDto> PointMoments { get; set; } = new();
        public List<DistributedDto> DistributedMoments { get; set; } = new();
        public List<NodalDto> SupportDisplacements { get; set; } = new();
        public List<MemberTemperatureDto> TemperatureLoads { get; set; } = new();
        public List<ElongationDto> Elongations { get; set; } = new();
        public List<ShellPressureDto> ShellPressures { get; set; } = new();
        public List<ShellTemperatureDto> ShellTemperatures { get; set; } = new();
        public List<ShellPointDto> ShellPointLoads { get; set; } = new();
        public List<ShellEdgeDto> ShellEdgeLoads { get; set; } = new();
        public List<SolidFaceDto> SolidFaceLoads { get; set; } = new();
        public List<SolidTemperatureDto> SolidTemperatures { get; set; } = new();
        public List<SolidPressureDto> SolidPressures { get; set; } = new();
    }

    private sealed record NodalDto(int Node, double[] Values);

    private sealed record UniformDto(int Member, LoadDirection Direction, double Value, bool Projected);

    private sealed record DistributedDto(
        int Member, LoadDirection Direction, double StartValue, double EndValue, double StartPosition, double? EndPosition, bool Projected);

    private sealed record PointDto(int Member, LoadDirection Direction, double Value, double Position);

    private sealed record MemberTemperatureDto(int Member, double Uniform, double GradientY, double GradientZ, double? UniformAtEnd);

    private sealed record ElongationDto(int Member, double Value);

    private sealed record ShellPressureDto(int Shell, double Value, ShellLoadDirection Direction, double[]? NodeValues, bool Follower = false);

    private sealed record ShellTemperatureDto(int Shell, double Uniform, double Gradient);

    private sealed record ShellPointDto(int Shell, double[] Point, double[] Force);

    private sealed record ShellEdgeDto(int Shell, int Edge, double[] Force, double[]? ForceAtEnd);
}

/// <summary>Resultado da migração de um arquivo <c>.reacao</c> de versão anterior.</summary>
/// <param name="FromVersion">Versão do arquivo lido.</param>
/// <param name="ToVersion">Versão para a qual o modelo foi convertido.</param>
/// <param name="Notes">O que foi convertido e o que o usuário precisa completar, em frases prontas para a tela.</param>
public sealed record FileMigration(int FromVersion, int ToVersion, IReadOnlyList<string> Notes);
