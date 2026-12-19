using System.Security.Cryptography;

namespace WithK.Core;

/// <summary>
/// Varredura recursiva + classificação contextual (spec §3.1–3.3).
/// Não remove nada: apenas produz <see cref="Finding"/>s com evidências.
/// Assíncrona, cancelável e com memória proporcional ao número de diretórios
/// (arquivos comuns não são retidos, só os que viram recomendação ou candidatos a duplicata).
/// </summary>
public sealed class StorageAnalyzer
{
    private readonly ProtectionService _protection;
    private readonly SystemContext _ctx;

    public StorageAnalyzer(ProtectionService protection)
    {
        _protection = protection;
        _ctx = protection.Context;
    }

    private enum GroupKind { None, Cache, BuildArtifact, TempSubfolder }

    private sealed class DirNode
    {
        public required string Path;
        public int Parent;
        public GroupKind Group;
        public int GroupAncestor = -1; // índice do nó de grupo que contém este (inclusive)
        public long Size;
        public long Files;
        public DateTime Newest = DateTime.MinValue;
        public DateTime NewestOutsideGroups = DateTime.MinValue;
        public bool HasBinary;
        public bool HasSensitive;
        public bool Incomplete; // algum subitem inacessível ou pulado
        public DateTime Created;
        public FileAttributes Attributes;
    }

    /// <summary>FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS (arquivos sob demanda, ex.: OneDrive).</summary>
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    private static readonly HashSet<string> CacheDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache", "Caches", "cache2", "Code Cache", "GPUCache", "ShaderCache", "GrShaderCache", "DawnCache",
        "DawnGraphiteCache", "DawnWebGPUCache", "Service Worker\\CacheStorage", "INetCache", "D3DSCache",
        "__pycache__", ".cache", "CachedData", "CachedExtensionVSIXs", "Crashpad", "CrashDumps",
        "ThumbCacheToDelete", "NuGetScratch", "pip-cache", "yarn-cache", ".parcel-cache", ".next\\cache",
    };

    private static readonly HashSet<string> TempExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".temp", ".crdownload", ".partial", ".part", ".download", ".~tmp", ".dmp.tmp",
    };

    private static readonly HashSet<string> InstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".exe",
    };

    public Task<ScanResult> AnalyzeAsync(ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken ct)
        => Task.Run(() => Analyze(options, progress, ct), ct);

    private ScanResult Analyze(ScanOptions o, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var nodes = new List<DirNode>();
        var findings = new List<Finding>();
        var errors = new List<string>();
        var dupCandidates = new Dictionary<long, List<FileEntry>>();
        long files = 0, bytes = 0, protectedSkipped = 0;
        bool cancelled = false;
        var lastReport = DateTime.UtcNow;
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var stack = new Stack<int>();
        foreach (var raw in o.Roots)
        {
            var root = PathUtil.Normalize(raw);
            if (!Directory.Exists(root))
            {
                errors.Add($"Diretório não encontrado: {root}");
                continue;
            }
            var canonical = PathUtil.Canonicalize(root);
            if (!seenRoots.Add(canonical))
                continue; // raiz repetida ou equivalente
            if (_protection.IsInsideProtectedArea(root))
            {
                errors.Add($"Diretório protegido, não analisado: {root}");
                protectedSkipped++;
                continue;
            }
            var info = new DirectoryInfo(root);
            nodes.Add(new DirNode { Path = root, Parent = -1, Created = SafeUtc(() => info.CreationTimeUtc), Attributes = info.Attributes });
            stack.Push(nodes.Count - 1);
        }

        var enumOpts = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
        };

        // ---- Fase 1: caminhada ----
        try
        {
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                int idx = stack.Pop();
                var node = nodes[idx];
                bool inGroup = node.GroupAncestor >= 0;

                IEnumerable<FileSystemInfo> children;
                try
                {
                    children = new DirectoryInfo(node.Path).EnumerateFileSystemInfos("*", enumOpts);
                }
                catch (Exception ex)
                {
                    node.Incomplete = true;
                    errors.Add($"{node.Path}: {ex.Message}");
                    continue;
                }

                try
                {
                    foreach (var child in children)
                    {
                        ct.ThrowIfCancellationRequested();
                        var attrs = child.Attributes;
                        bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;

                        if (child is DirectoryInfo dir)
                        {
                            // Nunca seguir junctions/symlinks: evita loops, contagem dupla e escapar para áreas protegidas.
                            if (isReparse)
                            {
                                node.Incomplete = true;
                                continue;
                            }
                            if (_protection.IsInsideProtectedArea(dir.FullName))
                            {
                                node.Incomplete = true;
                                protectedSkipped++;
                                continue;
                            }
                            var childNode = new DirNode
                            {
                                Path = dir.FullName,
                                Parent = idx,
                                Created = SafeUtc(() => dir.CreationTimeUtc),
                                Attributes = attrs,
                                GroupAncestor = node.GroupAncestor,
                            };
                            if (!inGroup)
                            {
                                childNode.Group = DetectGroup(dir.FullName, dir.Name);
                                if (childNode.Group != GroupKind.None)
                                    childNode.GroupAncestor = nodes.Count;
                            }
                            nodes.Add(childNode);
                            stack.Push(nodes.Count - 1);
                        }
                        else if (child is FileInfo fi)
                        {
                            long size;
                            DateTime mod, created, access;
                            try
                            {
                                size = fi.Length;
                                mod = fi.LastWriteTimeUtc;
                                created = fi.CreationTimeUtc;
                                access = fi.LastAccessTimeUtc;
                            }
                            catch
                            {
                                node.Incomplete = true;
                                continue;
                            }

                            files++;
                            bytes += size;
                            node.Files++;
                            node.Size += size;
                            if (mod > node.Newest) node.Newest = mod;
                            if (!inGroup && mod > node.NewestOutsideGroups) node.NewestOutsideGroups = mod;
                            var ext = fi.Extension;
                            if (ProtectionService.BinaryExtensions.Contains(ext)) node.HasBinary = true;
                            if (ProtectionService.SensitiveExtensions.Contains(ext)) node.HasSensitive = true;

                            if (isReparse)
                                continue; // links de arquivo: não recomendar

                            if (!inGroup)
                            {
                                var entry = new FileEntry(fi.FullName, false, size, created, mod,
                                    _ctx.LastAccessReliable ? access : null, attrs);
                                var f = ClassifyFile(entry, node, o);
                                if (f != null)
                                    findings.Add(f);
                                if (o.FindDuplicates && size >= o.DuplicateMinSize &&
                                    !ProtectionService.BinaryExtensions.Contains(ext) &&
                                    (attrs & (FileAttributes.System | FileAttributes.Offline | RecallOnDataAccess)) == 0)
                                {
                                    if (!dupCandidates.TryGetValue(size, out var list))
                                        dupCandidates[size] = list = new List<FileEntry>(2);
                                    list.Add(entry);
                                }
                            }

                            if (progress != null && (DateTime.UtcNow - lastReport).TotalMilliseconds > 150)
                            {
                                lastReport = DateTime.UtcNow;
                                progress.Report(new ScanProgress(files, nodes.Count, bytes, node.Path));
                            }
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    node.Incomplete = true;
                    errors.Add($"{node.Path}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        if (cancelled)
        {
            // Resultado parcial pode ser enganoso (pastas com tamanho incompleto): só devolve achados por arquivo.
            return new ScanResult
            {
                Findings = findings.Where(f => !f.Entry.IsDirectory).ToList(),
                FilesScanned = files, BytesScanned = bytes, ProtectedItemsSkipped = protectedSkipped,
                Errors = errors, Cancelled = true,
            };
        }

        // ---- Fase 2: agregação pós-ordem (filhos sempre têm índice maior que o pai) ----
        for (int i = nodes.Count - 1; i > 0; i--)
        {
            var n = nodes[i];
            if (n.Parent < 0) continue;
            var p = nodes[n.Parent];
            p.Size += n.Size;
            p.Files += n.Files;
            if (n.Newest > p.Newest) p.Newest = n.Newest;
            if (n.NewestOutsideGroups > p.NewestOutsideGroups) p.NewestOutsideGroups = n.NewestOutsideGroups;
            p.HasBinary |= n.HasBinary;
            p.HasSensitive |= n.HasSensitive;
            p.Incomplete |= n.Incomplete;
        }

        // ---- Fase 3: achados de diretório ----
        var folderFindings = new List<Finding>();
        for (int i = 0; i < nodes.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var n = nodes[i];
            if (n.Parent < 0 || n.Size == 0) continue; // nunca recomendar a raiz escolhida pelo usuário
            Finding? f = n.Group switch
            {
                GroupKind.Cache => ClassifyCacheDir(n, nodes, o),
                GroupKind.BuildArtifact => ClassifyBuildArtifact(n, nodes, o),
                GroupKind.TempSubfolder => ClassifyTempSubfolder(n, o),
                _ when n.GroupAncestor < 0 => ClassifyPlainDir(n, nodes, o),
                _ => null,
            };
            if (f != null)
                folderFindings.Add(f);
        }

        // Mantém só o achado de diretório mais alto; remove achados contidos nele.
        folderFindings = folderFindings.OrderBy(f => f.FullPath.Length).ToList();
        var keptFolders = new List<Finding>();
        foreach (var f in folderFindings)
            if (!keptFolders.Any(k => PathUtil.IsUnder(f.FullPath, k.FullPath)))
                keptFolders.Add(f);
        findings.RemoveAll(f => keptFolders.Any(k => PathUtil.IsUnder(f.FullPath, k.FullPath)));
        findings.AddRange(keptFolders);

        // ---- Fase 4: duplicatas ----
        if (o.FindDuplicates)
        {
            try
            {
                FindDuplicates(dupCandidates, findings, keptFolders, o, ct, progress, files, nodes.Count, bytes);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
        }

        // ---- Fase 5: verificação final de proteção (redundante por design) ----
        foreach (var f in findings)
        {
            var reason = _protection.GetProtectionReason(f.FullPath);
            if (reason != null)
            {
                f.Confidence = Confidence.Protected;
                f.Reasons.Add(reason);
            }
        }
        findings.RemoveAll(f => f.Confidence == Confidence.Protected);

        return new ScanResult
        {
            Findings = findings.OrderByDescending(f => f.Confidence).ThenByDescending(f => f.Size).ToList(),
            FilesScanned = files,
            BytesScanned = bytes,
            ProtectedItemsSkipped = protectedSkipped,
            Errors = errors,
            Cancelled = cancelled,
        };
    }

    // ================= Detecção de grupos =================

    private GroupKind DetectGroup(string fullPath, string name)
    {
        var parent = Path.GetDirectoryName(fullPath);
        if (parent != null && _ctx.UserTempDirs.Any(t => t.Equals(PathUtil.Normalize(parent), StringComparison.OrdinalIgnoreCase)))
            return GroupKind.TempSubfolder;

        if (CacheDirNames.Contains(name))
            return GroupKind.Cache;
        var parentName = parent is null ? null : Path.GetFileName(parent);
        if (parentName != null && CacheDirNames.Contains(parentName + "\\" + name))
            return GroupKind.Cache;

        if (parent != null && IsBuildArtifact(parent, name))
            return GroupKind.BuildArtifact;

        return GroupKind.None;
    }

    /// <summary>Artefatos regeneráveis de projetos, só quando o manifesto do projeto está ao lado.</summary>
    private static bool IsBuildArtifact(string parent, string name)
    {
        bool Has(string pattern)
        {
            try { return Directory.EnumerateFiles(parent, pattern).Any(); }
            catch { return false; }
        }
        return name.ToLowerInvariant() switch
        {
            "node_modules" => Has("package.json"),
            "bin" or "obj" => Has("*.csproj") || Has("*.fsproj") || Has("*.vbproj"),
            "target" => Has("Cargo.toml") || Has("pom.xml"),
            ".gradle" or "build" => Has("build.gradle") || Has("build.gradle.kts"),
            ".venv" or "venv" => File.Exists(System.IO.Path.Combine(parent, name, "pyvenv.cfg")) &&
                                 (Has("requirements*.txt") || Has("pyproject.toml") || Has("setup.py") || Has("Pipfile")),
            ".pytest_cache" or ".mypy_cache" or ".tox" => true,
            _ => false,
        };
    }

    // ================= Classificação de arquivos =================

    private Finding? ClassifyFile(FileEntry e, DirNode dir, ScanOptions o)
    {
        var age = o.NowUtc - e.ModifiedUtc;
        var ext = e.Extension;
        var name = e.Name;
        bool inUserTemp = _ctx.UserTempDirs.Any(t => t.Equals(dir.Path, StringComparison.OrdinalIgnoreCase));
        bool inDownloads = _ctx.DownloadsDir != null && PathUtil.IsUnder(dir.Path, PathUtil.Normalize(_ctx.DownloadsDir));
        bool isBinary = ProtectionService.BinaryExtensions.Contains(ext);
        bool isInstaller = inDownloads && InstallerExtensions.Contains(ext) &&
                           (ext != ".exe" || LooksLikeInstallerName(name));

        Finding? f = null;
        Finding New(Category c, Confidence conf, string reason)
        {
            var x = new Finding { Entry = e, Category = c, Confidence = conf };
            x.Reasons.Add(reason);
            return x;
        }

        if (inUserTemp)
        {
            f = age >= o.TempMinAge
                ? New(Category.Temporary, Confidence.High, $"Na pasta temporária do usuário e sem modificação há {Days(age)} dias")
                : New(Category.Temporary, Confidence.Low, "Na pasta temporária, mas modificado recentemente");
        }
        else if (TempExtensions.Contains(ext) || name.StartsWith("~$", StringComparison.Ordinal))
        {
            f = New(Category.Temporary, age >= o.TempMinAge ? Confidence.Moderate : Confidence.Low,
                "Nome/extensão de arquivo temporário ou download incompleto");
        }
        else if (isInstaller)
        {
            f = New(Category.AppResidue, Confidence.Moderate, "Instalador em Downloads; a aplicação pode ser reinstalada a partir da fonte original");
            f.Reasons.Add($"Sem modificação há {Days(age)} dias");
        }
        else if (ext is ".dmp" or ".mdmp" or ".hdmp")
        {
            f = New(Category.AppResidue, Confidence.Moderate, "Despejo de memória (crash dump)");
        }
        else if ((ext is ".log" or ".etl" or ".old") && age > TimeSpan.FromDays(30))
        {
            f = New(Category.AppResidue, Confidence.Moderate, $"Log/arquivo residual sem modificação há {Days(age)} dias");
        }
        else if (e.Size >= o.LargeFileThreshold)
        {
            f = New(Category.Large, Confidence.Low, $"Arquivo volumoso ({PathUtil.FormatSize(e.Size)}); requer revisão individual");
        }
        else if (age >= o.OldThreshold && (e.AccessedUtc is null || o.NowUtc - e.AccessedUtc.Value >= o.OldThreshold))
        {
            // Só vale a pena mostrar arquivos antigos que ocupem espaço relevante.
            if (e.Size >= 10L * 1024 * 1024)
                f = New(Category.Old, Confidence.Low, $"Sem modificação há {Days(age)} dias" +
                    (e.AccessedUtc is null ? " (último acesso não confiável neste sistema)" : " e sem acesso recente"));
        }

        if (f is null)
            return null;

        ApplyGates(f, dir.Path, o, allowBinary: inUserTemp || isInstaller);
        return f;
    }

    private static bool LooksLikeInstallerName(string name)
    {
        var n = name.ToLowerInvariant();
        return n.Contains("setup") || n.Contains("install") || n.Contains("installer") || n.Contains("_x64") ||
               n.Contains("-x64") || n.Contains("win64") || n.Contains("amd64");
    }

    /// <summary>Regras de segurança comuns que só podem reduzir a confiança.</summary>
    private void ApplyGates(Finding f, string dirPath, ScanOptions o, bool allowBinary)
    {
        var e = f.Entry;
        if (!e.IsDirectory)
        {
            if (!allowBinary && ProtectionService.BinaryExtensions.Contains(e.Extension))
                f.Cap(Confidence.Protected, "Binário/componente executável: preservado");
            if (ProtectionService.SensitiveExtensions.Contains(e.Extension))
                f.Cap(Confidence.Low, "Pode conter configuração ou dados do usuário");
            if ((e.Attributes & FileAttributes.System) != 0)
                f.Cap(Confidence.Protected, "Atributo de sistema");
            if ((e.Attributes & (FileAttributes.Offline | RecallOnDataAccess)) != 0)
                f.Cap(Confidence.Low, "Arquivo na nuvem / sob demanda");
        }

        if (o.NowUtc - e.ModifiedUtc < o.RecentActivityWindow)
            f.Cap(Confidence.Low, "Atividade recente detectada");

        if (IsUnderAppData(dirPath) && f.Category is not (Category.Cache or Category.Temporary or Category.Orphan))
            f.Cap(Confidence.Low, "Dentro de AppData: requer revisão");

        if (ProtectionService.LooksLikeAppDirectory(dirPath) && !allowBinary && f.Category != Category.Cache)
            f.Cap(Confidence.Low, "Pasta contém executáveis (possível diretório de aplicação)");

        if (!e.IsDirectory && f.Confidence >= Confidence.Moderate && ProtectionService.IsLocked(e.FullPath))
            f.Cap(Confidence.Low, "Arquivo em uso por outro processo");
    }

    // ================= Classificação de diretórios =================

    private Finding? ClassifyCacheDir(DirNode n, List<DirNode> nodes, ScanOptions o)
    {
        var f = DirFinding(n, Category.Cache, Confidence.High, "Cache reconhecido; pode ser regenerado pela aplicação");
        var owner = AppDataOwner(n.Path);
        if (owner != null)
        {
            bool running = _protection.IsProcessRunning(owner);
            var app = _protection.FindOwningApp(owner);
            if (running)
                f.Cap(Confidence.Moderate, $"Aplicação \"{owner}\" está em execução");
            if (app is null && !running)
                f.Reasons.Add($"Nenhuma aplicação instalada correspondente a \"{owner}\" (cache possivelmente órfão)");
            else if (app != null)
                f.Reasons.Add($"Pertence a: {app.DisplayName}");
        }
        else if (!IsUnderAppData(n.Path))
        {
            f.Cap(Confidence.Moderate, "Pasta de cache fora de AppData: confirme que não contém dados próprios");
        }
        ApplyDirGates(f, n, o, allowBinary: false);
        return f;
    }

    private Finding? ClassifyBuildArtifact(DirNode n, List<DirNode> nodes, ScanOptions o)
    {
        var project = nodes[n.Parent];
        var projectAge = o.NowUtc - project.NewestOutsideGroups;
        var name = Path.GetFileName(n.Path);
        var f = DirFinding(n, Category.Cache, projectAge > TimeSpan.FromDays(90) ? Confidence.Moderate : Confidence.Low,
            $"Artefato regenerável de projeto ({name}); restaurável pela ferramenta de build");
        f.Reasons.Add(project.NewestOutsideGroups == DateTime.MinValue
            ? "Projeto sem arquivos-fonte detectados"
            : $"Código do projeto sem modificação há {Days(projectAge)} dias");
        ApplyDirGates(f, n, o, allowBinary: true);
        return f;
    }

    private Finding? ClassifyTempSubfolder(DirNode n, ScanOptions o)
    {
        var age = o.NowUtc - n.Newest;
        var f = age >= o.TempMinAge
            ? DirFinding(n, Category.Temporary, Confidence.High, $"Subpasta da pasta temporária sem atividade há {Days(age)} dias")
            : DirFinding(n, Category.Temporary, Confidence.Low, "Subpasta temporária com atividade recente");
        ApplyDirGates(f, n, o, allowBinary: true);
        return f;
    }

    private Finding? ClassifyPlainDir(DirNode n, List<DirNode> nodes, ScanOptions o)
    {
        // Pastas órfãs em AppData\Local|Roaming\<App>
        var parent = nodes[n.Parent];
        if (IsAppDataBase(parent.Path) && n.Newest != DateTime.MinValue)
        {
            var name = Path.GetFileName(n.Path);
            if (IsWellKnownAppDataFolder(name))
                return null;
            var age = o.NowUtc - n.Newest;
            if (age < TimeSpan.FromDays(180) || _protection.FindOwningApp(name) != null || _protection.IsProcessRunning(name))
                return null;
            var f = DirFinding(n, Category.Orphan, n.HasBinary ? Confidence.Low : Confidence.Moderate,
                $"Nenhuma aplicação instalada ou processo corresponde a \"{name}\"");
            f.Reasons.Add($"Sem atividade há {Days(age)} dias");
            if (n.HasBinary) f.Reasons.Add("Contém executáveis: pode ser uma aplicação portátil");
            ApplyDirGates(f, n, o, allowBinary: true);
            return f;
        }

        // Pastas abandonadas fora de AppData
        if (IsUnderAppData(n.Path))
            return null;
        if (n.Size < o.AbandonedFolderMinSize || n.Newest == DateTime.MinValue)
            return null;
        var idle = o.NowUtc - n.Newest;
        if (idle < o.AbandonedFolderThreshold)
            return null;
        // Só a pasta mais alta que satisfaz o critério (o pai também satisfaz? então o pai será reportado).
        if (parent.Parent >= 0 && parent.Size >= o.AbandonedFolderMinSize && o.NowUtc - parent.Newest >= o.AbandonedFolderThreshold
            && parent.GroupAncestor < 0)
            return null;
        var af = DirFinding(n, Category.AbandonedFolder, Confidence.Low,
            $"Nenhum arquivo modificado há {Days(idle)} dias ({n.Files} arquivos)");
        if (n.HasBinary) af.Cap(Confidence.Protected, "Contém executáveis: possível aplicação portátil");
        ApplyDirGates(af, n, o, allowBinary: true);
        return af;
    }

    private Finding DirFinding(DirNode n, Category c, Confidence conf, string reason)
    {
        var entry = new FileEntry(n.Path, true, n.Size, n.Created, n.Newest == DateTime.MinValue ? n.Created : n.Newest, null, n.Attributes);
        var f = new Finding { Entry = entry, Category = c, Confidence = conf };
        f.Reasons.Add(reason);
        return f;
    }

    private void ApplyDirGates(Finding f, DirNode n, ScanOptions o, bool allowBinary)
    {
        if (n.Newest != DateTime.MinValue && o.NowUtc - n.Newest < o.RecentActivityWindow)
            f.Cap(Confidence.Low, "Atividade recente na pasta");
        if (n.Incomplete)
            f.Cap(Confidence.Low, "Pasta contém itens inacessíveis, links ou áreas protegidas");
        if (n.HasSensitive && f.Category is not (Category.Cache or Category.Temporary))
            f.Cap(Confidence.Low, "Contém arquivos de configuração ou dados");
        if (!allowBinary && n.HasBinary)
            f.Cap(Confidence.Low, "Contém executáveis");
        if ((n.Attributes & FileAttributes.System) != 0)
            f.Cap(Confidence.Protected, "Atributo de sistema");
    }

    // ================= Duplicatas =================

    private void FindDuplicates(Dictionary<long, List<FileEntry>> bySize, List<Finding> findings, List<Finding> folders,
        ScanOptions o, CancellationToken ct, IProgress<ScanProgress>? progress, long files, long dirs, long bytes)
    {
        var byPath = findings.Where(f => !f.Entry.IsDirectory).ToDictionary(f => f.FullPath, StringComparer.OrdinalIgnoreCase);
        int groupNo = 0;
        foreach (var (size, list) in bySize)
        {
            if (list.Count < 2) continue;
            // Arquivos já cobertos por uma recomendação de pasta não entram.
            var candidates = list.Where(e => !folders.Any(k => PathUtil.IsUnder(e.FullPath, k.FullPath))).ToList();
            if (candidates.Count < 2) continue;

            foreach (var partialGroup in candidates.GroupBy(e => Hash(e.FullPath, 64 * 1024, ct)).Where(g => g.Key != null && g.Count() > 1))
            {
                progress?.Report(new ScanProgress(files, dirs, bytes, "Comparando duplicatas: " + partialGroup.First().Name));
                var fullGroups = size <= 64 * 1024
                    ? new[] { partialGroup.AsEnumerable() }
                    : partialGroup.GroupBy(e => Hash(e.FullPath, long.MaxValue, ct)).Where(g => g.Key != null && g.Count() > 1).Select(g => g.AsEnumerable()).ToArray();

                foreach (var group in fullGroups)
                {
                    var members = group.ToList();
                    if (members.Count < 2) continue;
                    groupNo++;
                    // Mantém a cópia mais antiga (provável original); empate: caminho mais curto.
                    var keep = members.OrderBy(m => m.CreatedUtc).ThenBy(m => m.FullPath.Length).First();
                    foreach (var m in members)
                    {
                        if (ReferenceEquals(m, keep)) continue;
                        if (!byPath.TryGetValue(m.FullPath, out var f))
                        {
                            f = new Finding { Entry = m, Category = Category.Duplicate, Confidence = Confidence.Moderate };
                            findings.Add(f);
                            byPath[m.FullPath] = f;
                        }
                        else if (f.Confidence == Confidence.Protected)
                        {
                            continue;
                        }
                        else
                        {
                            f.Category = Category.Duplicate;
                            if (f.Confidence < Confidence.Moderate) { /* mantém a confiança menor já calculada */ }
                            else f.Confidence = Confidence.Moderate; // duplicata nunca é Alta
                        }
                        f.DuplicateGroup = $"D{groupNo}";
                        f.DuplicateOf = keep.FullPath;
                        f.Reasons.Add($"Conteúdo idêntico (SHA-256) a: {keep.FullPath}");
                        ApplyGates(f, Path.GetDirectoryName(m.FullPath)!, o, allowBinary: false);
                    }
                }
            }
        }
    }

    /// <summary>SHA-256 dos primeiros <paramref name="limit"/> bytes; null se não legível.</summary>
    private static string? Hash(string path, long limit, CancellationToken ct)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[1 << 16];
            long remaining = limit;
            int read;
            while (remaining > 0 && (read = fs.Read(buf, 0, (int)Math.Min(buf.Length, remaining))) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.AppendData(buf, 0, read);
                remaining -= read;
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    // ================= Auxiliares =================

    private bool IsAppDataBase(string path) =>
        (_ctx.LocalAppData != null && PathUtil.Normalize(_ctx.LocalAppData).Equals(path, StringComparison.OrdinalIgnoreCase)) ||
        (_ctx.RoamingAppData != null && PathUtil.Normalize(_ctx.RoamingAppData).Equals(path, StringComparison.OrdinalIgnoreCase));

    private bool IsUnderAppData(string path) =>
        (_ctx.LocalAppData != null && PathUtil.IsUnder(path, PathUtil.Normalize(_ctx.LocalAppData))) ||
        (_ctx.RoamingAppData != null && PathUtil.IsUnder(path, PathUtil.Normalize(_ctx.RoamingAppData))) ||
        path.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Nome da pasta de aplicação em AppData\Local|Roaming\&lt;App&gt;\..., se houver.</summary>
    private string? AppDataOwner(string path)
    {
        foreach (var baseDir in new[] { _ctx.LocalAppData, _ctx.RoamingAppData })
        {
            if (baseDir is null) continue;
            var b = PathUtil.Normalize(baseDir);
            if (PathUtil.IsUnder(path, b) && path.Length > b.Length + 1)
            {
                var rest = path[(b.Length + 1)..];
                var first = rest.Split('\\')[0];
                // Pastas de fabricante (ex.: Google\Chrome): usa o segundo nível quando existir.
                var parts = rest.Split('\\');
                if (parts.Length > 2 && IsVendorFolder(first))
                    return parts[1];
                return first;
            }
        }
        return null;
    }

    private static bool IsVendorFolder(string name) => name.ToLowerInvariant() is
        "google" or "microsoft" or "mozilla" or "adobe" or "jetbrains" or "nvidia" or "nvidia corporation" or "amd" or "intel";

    private static bool IsWellKnownAppDataFolder(string name) => name.ToLowerInvariant() is
        "microsoft" or "packages" or "programs" or "temp" or "connecteddevicesplatform" or "comms" or "d3dscache"
        or "crashdumps" or "virtualstore" or "publishers" or "history" or "low" or "application data";

    private static int Days(TimeSpan t) => Math.Max(0, (int)t.TotalDays);

    private static DateTime SafeUtc(Func<DateTime> get)
    {
        try { return get(); } catch { return DateTime.MinValue; }
    }
}
