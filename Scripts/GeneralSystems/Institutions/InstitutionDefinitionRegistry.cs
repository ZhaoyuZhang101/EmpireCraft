using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 制度定义表。载入器直接扫 InstitutionTrees/ 目录：
//   InstitutionTrees/Settings.json   全局设置（文明等级门槛 + 吸收规则）
//   InstitutionTrees/<线 id>.json    一条科技线，文件名即线 id
//   InstitutionTrees/Common/*.json   公共制度模板，可被任意线用 {"template": "..."} 实例化
//
// 目录里每多一个 json 就多一条线，不需要改任何代码；文化通过 CultureRule.jsonc 里
// setting.institution_line 认领自己属于哪条线。
//
// 这里刻意不再从 Regimes/Configs/*/SystemConfig.json 里读树：制度归属文化（进而归属线），
// 跟政体不是一回事，挂在政体配置里会导致"改了政体就换了一棵树"，也没法表达一条线内部
// 本来就包含的政体演进（比如华夏线的郡县制会把周制政体改成律令政体）。
public static class InstitutionDefinitionRegistry
{
    public const string SettingsFileName = "Settings.json";
    public const string FolderName = "InstitutionTrees";
    public const string CommonFolderName = "Common";

    // 树状图/文明等级里分支的默认顺序；配置里出现的其它分支排在后面
    private static readonly string[] PreferredBranchOrder = { "administration", "finance", "military", "society", "production" };

    private static readonly Dictionary<string, InstitutionNodeConfig> Definitions = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, InstitutionTreeConfig> Trees = new(StringComparer.Ordinal);
    private static readonly HashSet<string> InvalidNodes = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, JObject> Templates = new(StringComparer.Ordinal);
    private static List<string> _branches = new();

    private static readonly HashSet<string> SupportedEffects = new(StringComparer.Ordinal)
    {
        "add_mandate", "change_tax_level", "set_regime_option", "modify_faction_power", "enable_claim",
        "change_regime", "unlock_succession_law", "set_succession_law", "grant_trait", "abolish_monarchy",
        "open_private_land_market", "enact_law", "relieve_malady"
    };

    // 可以在同文化的其他政权身上幂等重放的"持久状态"效果。
    // 剩下的（add_mandate / modify_faction_power / change_regime）是一次性的，只作用于
    // 真正推完这次改革的那个政权——否则"同文化共享"会变成每个同文化帝国都被扣一次正统、
    // 都被强行改一次政体。
    // unlock_succession_law 写的是 CultureInstitutionState（按文化，不按帝国），幂等 add，
    // 同样适合归进共享效果。grant_trait 给士兵发特质、不给已经有的人重发，也是幂等的，
    // 而且要覆盖同文化的其它政权(不只是推完改革的那一个)，同样归进共享效果。
    private static readonly HashSet<string> SharedEffects = new(StringComparer.Ordinal)
    {
        "change_tax_level", "set_regime_option", "enable_claim", "unlock_succession_law", "set_succession_law",
        "grant_trait", "open_private_land_market", "enact_law"
    };

    public static InstitutionGlobalConfig Global { get; private set; } = new();

    public static IEnumerable<InstitutionNodeConfig> All => Definitions.Values.Where(IsValid);

    public static IReadOnlyList<string> Lines => Trees.Keys.OrderBy(line => line, StringComparer.Ordinal).ToList();

    // 所有有效节点用到的分支，按默认顺序排列
    public static IReadOnlyList<string> Branches => _branches;

    public static IReadOnlyCollection<string> TemplateIds => Templates.Keys;

    public static bool IsSharedEffect(string type) =>
        !string.IsNullOrWhiteSpace(type) && SharedEffects.Contains(type);

    public static bool HasLine(string line) =>
        !string.IsNullOrWhiteSpace(line) && Trees.ContainsKey(line);

    // 未配置科技线时可使用显式默认线；不能按文件名顺序随机借用另一文化的线。
    public static string ResolveLine(string line)
    {
        if (HasLine(line)) return line;
        if (HasLine(Global.default_line)) return Global.default_line;
        return "";
    }

    public static void Load()
    {
        Definitions.Clear();
        lock (LineCacheLock) LineCache.Clear();
        Trees.Clear();
        InvalidNodes.Clear();
        Templates.Clear();
        _branches = new List<string>();
        Global = new InstitutionGlobalConfig();
        InstitutionConfigNormalizer.Normalize(Global);

        string folder = Path.Combine(ModClass._declare.FolderPath, FolderName);
        if (!Directory.Exists(folder))
        {
            LogService.LogWarning($"未发现制度配置目录: {folder}，制度系统将没有任何可研究节点。");
            return;
        }

        string settingsPath = Path.Combine(folder, SettingsFileName);
        if (File.Exists(settingsPath))
        {
            try
            {
                InstitutionGlobalConfig parsed =
                    JsonConvert.DeserializeObject<InstitutionGlobalConfig>(File.ReadAllText(settingsPath));
                if (parsed != null)
                {
                    Global = parsed;
                    InstitutionConfigNormalizer.Normalize(Global);
                }
            }
            catch (Exception exception)
            {
                LogService.LogError($"制度全局设置读取失败，改用内置默认值: {exception}");
            }
        }
        else
        {
            LogService.LogWarning($"未发现 {settingsPath}，制度全局设置改用内置默认值。");
        }

        LoadTemplates(Path.Combine(folder, CommonFolderName));

        foreach (string path in Directory.GetFiles(folder, "*.json").OrderBy(path => path, StringComparer.Ordinal))
        {
            string fileName = Path.GetFileName(path);
            if (string.Equals(fileName, SettingsFileName, StringComparison.OrdinalIgnoreCase)) continue;
            string lineId = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(lineId)) continue;
            try
            {
                InstitutionTreeConfig tree = ExpandTemplates(lineId, JObject.Parse(File.ReadAllText(path)))
                    .ToObject<InstitutionTreeConfig>();
                if (tree == null) continue;
                // 文件名就是线 id，配置里写的 line 字段一律忽略，免得两处对不上
                tree.line = lineId;
                InstitutionConfigNormalizer.Normalize(tree);
                IdeologyInstitutionPaths.AddTo(tree);
                ProductionInstitutionPaths.AddTo(tree);
                InstitutionConfigNormalizer.Normalize(tree);
                Trees[lineId] = tree;
                foreach (InstitutionNodeConfig node in tree.nodes)
                {
                    if (node == null || string.IsNullOrWhiteSpace(node.id))
                    {
                        LogService.LogWarning($"{lineId} 线存在无 id 的制度节点，已跳过。");
                        continue;
                    }
                    if (Definitions.ContainsKey(node.id))
                    {
                        LogService.LogWarning($"制度节点 id 重复: {node.id}，已保留首个定义。");
                        continue;
                    }
                    Definitions[node.id] = node;
                }
                LogService.LogInfo($"加载制度线完成: {lineId}，节点 {tree.nodes.Count} 个。");
            }
            catch (Exception exception)
            {
                LogService.LogError($"制度线 {lineId} 读取失败: {exception}");
            }
        }

        Validate();
        _branches = Definitions.Values.Where(IsValid).Select(node => node.branch).Distinct()
            .OrderBy(branch => Array.IndexOf(PreferredBranchOrder, branch) is var index && index >= 0
                ? index
                : int.MaxValue)
            .ThenBy(branch => branch, StringComparer.Ordinal)
            .ToList();
        // 载入途中有人问过的(节点还没收齐、禁用名单还没定)作废
        lock (LineCacheLock) LineCache.Clear();
    }

    private static void LoadTemplates(string commonFolder)
    {
        if (!Directory.Exists(commonFolder)) return;
        foreach (string path in Directory.GetFiles(commonFolder, "*.json").OrderBy(path => path, StringComparer.Ordinal))
        {
            try
            {
                InstitutionTemplateFileConfig file =
                    JsonConvert.DeserializeObject<InstitutionTemplateFileConfig>(File.ReadAllText(path));
                foreach (JObject template in file?.templates ?? new List<JObject>())
                {
                    string id = template?.Value<string>("id")?.Trim();
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        LogService.LogWarning($"{Path.GetFileName(path)} 中存在无 id 的制度模板，已跳过。");
                        continue;
                    }
                    if (Templates.ContainsKey(id))
                    {
                        LogService.LogWarning($"制度模板 id 重复: {id}，已保留首个定义。");
                        continue;
                    }
                    // 模板不支持再引用模板，免得合并顺序和循环引用变得难以理解
                    template.Remove("template");
                    Templates[id] = template;
                }
            }
            catch (Exception exception)
            {
                LogService.LogError($"制度模板文件 {path} 读取失败: {exception}");
            }
        }
        if (Templates.Count > 0) LogService.LogInfo($"加载公共制度模板 {Templates.Count} 个。");
    }

    // 把线文件里 {"template": "x", ...} 形式的节点展开成完整节点：以模板为底，线里写出的字段覆盖
    // （对象逐字段合并，数组整体替换）。没写 id 时实例 id 为 "模板id@线id"。
    private static JObject ExpandTemplates(string lineId, JObject tree)
    {
        if (tree?["nodes"] is not JArray nodes) return tree ?? new JObject();
        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            if (nodes[i] is not JObject entry) continue;
            string templateId = entry.Value<string>("template")?.Trim();
            if (string.IsNullOrWhiteSpace(templateId)) continue;
            if (!Templates.TryGetValue(templateId, out JObject template))
            {
                LogService.LogWarning($"{lineId} 线的节点引用了不存在的制度模板 {templateId}，已跳过该节点。");
                nodes.RemoveAt(i);
                continue;
            }
            var merged = (JObject)template.DeepClone();
            merged.Merge(entry, new JsonMergeSettings
            {
                MergeArrayHandling = MergeArrayHandling.Replace,
                MergeNullValueHandling = MergeNullValueHandling.Merge
            });
            if (string.IsNullOrWhiteSpace(entry.Value<string>("id"))) merged["id"] = $"{templateId}@{lineId}";
            merged["template"] = templateId;
            nodes[i] = merged;
        }
        return tree;
    }

    // 声明了某个特性的全部有效节点（跨线）
    public static IEnumerable<InstitutionNodeConfig> GetNodesWithFeature(string feature) =>
        string.IsNullOrWhiteSpace(feature)
            ? Enumerable.Empty<InstitutionNodeConfig>()
            : All.Where(node => node.features.ContainsKey(feature));

    // 线的立宪规则：线 json 的 constitution 覆盖 Settings.json 的全局值
    public static IReadOnlyList<string> GetConstitutionRequiredFeatures(string line) =>
        GetTree(line)?.constitution?.required_features ?? Global.constitution.required_features;

    // 线的立宪科技前提：线 json 的 constitution.required_techs 覆盖全局值
    public static IReadOnlyList<string> GetConstitutionRequiredTechs(string line) =>
        GetTree(line)?.constitution?.required_techs ?? Global.constitution.required_techs ?? new List<string>();

    public static bool IsConstitutionRequiringCompositeEmpire(string line) =>
        GetTree(line)?.constitution?.requires_composite_empire ?? Global.constitution.requires_composite_empire;

    public static bool IsConstitutionEnabled(string line) =>
        Global.constitution.enabled && (GetTree(line)?.constitution?.enabled ?? true);

    private static void Validate()
    {
        foreach (InstitutionNodeConfig node in Definitions.Values)
        {
            bool dangling = false;
            foreach (string reference in node.requires.Concat(node.requires_any).Concat(node.replaces)
                         .Concat(node.exclusive_with))
            {
                if (!Definitions.TryGetValue(reference, out InstitutionNodeConfig target))
                {
                    LogService.LogWarning($"制度节点 {node.id} 引用了不存在的节点 {reference}，已禁用该节点。");
                    dangling = true;
                    continue;
                }
                if (!string.Equals(target.line, node.line, StringComparison.Ordinal))
                {
                    // 跨线引用是设计上的错误：每条线必须自成体系，外来制度只能靠"吸收"进来，
                    // 而吸收是直接获得、不查前置的，所以前置永远不该指向别的线。
                    LogService.LogWarning(
                        $"制度节点 {node.id}({node.line} 线) 引用了 {target.line} 线的 {reference}，" +
                        "线之间不应有前置/替代/互斥关系，已禁用该节点。");
                    dangling = true;
                }
            }
            if (dangling) InvalidNodes.Add(node.id);

            foreach (string required in GetAllPrerequisites(node))
            {
                if (Definitions.TryGetValue(required, out InstitutionNodeConfig prerequisite) &&
                    prerequisite.advancement > node.advancement)
                {
                    // 只是警告：树状图按等级分列，前置等级比自己高会让连线往回画。
                    // 同一等级的不算：树状图在一个等级里按前后次序再分小列(见 ShellTree 的 Step)，
                    // 如华夏的母系→父系→部落联盟→家天下→宗法、罗马的城邦共和→公民军团。以前同级也报，一开游戏就是十几条
                    LogService.LogWarning(
                        $"制度节点 {node.id}(等级 {node.advancement}) 的前置 {required}" +
                        $"(等级 {prerequisite.advancement}) 等级比它高，树状图上连线会往回画。");
                }
            }

            if (!string.IsNullOrWhiteSpace(node.regime) && !TryParseRegime(node.regime, out _))
            {
                LogService.LogWarning($"制度节点 {node.id} 的 regime = {node.regime} 不是有效的政体类型，已忽略。");
            }

            foreach (InstitutionEffectConfig effect in node.effects_on_start.Concat(node.effects_on_complete)
                         .Where(effect => effect != null && !string.IsNullOrWhiteSpace(effect.type) &&
                                          !SupportedEffects.Contains(effect.type)))
            {
                LogService.LogWarning($"制度节点 {node.id} 配置了未知效果 {effect.type}，运行时会跳过。");
            }
            foreach (InstitutionEffectConfig effect in node.effects_on_start.Concat(node.effects_on_complete)
                         .Where(effect => effect?.type == "set_regime_option" && string.IsNullOrEmpty(effect.option)))
                LogService.LogWarning($"制度节点 {node.id} 的 set_regime_option 没写 option(改哪一项)，运行时会跳过。");
        }

        foreach (string nodeId in Definitions.Keys.ToList())
        {
            if (HasCycle(nodeId, new HashSet<string>(StringComparer.Ordinal),
                    new HashSet<string>(StringComparer.Ordinal)))
            {
                InvalidNodes.Add(nodeId);
                LogService.LogWarning($"制度节点 {nodeId} 存在循环前置条件，已禁用。");
            }
        }

        // 被禁用节点的后代也一并禁用，否则玩家会看到一个永远无法满足前置的节点
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (InstitutionNodeConfig node in Definitions.Values)
            {
                if (InvalidNodes.Contains(node.id)) continue;
                bool anyBranchLost = node.requires_any.Count > 0 &&
                                     node.requires_any.All(required => InvalidNodes.Contains(required));
                if (!node.requires.Any(required => InvalidNodes.Contains(required)) && !anyBranchLost) continue;
                InvalidNodes.Add(node.id);
                LogService.LogWarning($"制度节点 {node.id} 的前置已被禁用，一并禁用。");
                changed = true;
            }
        }

        foreach (KeyValuePair<string, InstitutionTreeConfig> pair in Trees)
        {
            foreach (string rootId in pair.Value.root_nodes)
            {
                InstitutionNodeConfig root = Get(rootId);
                if (root == null)
                {
                    LogService.LogWarning($"{pair.Key} 线的根节点 {rootId} 不存在或已被禁用。");
                    continue;
                }
                if (!string.Equals(root.line, pair.Key, StringComparison.Ordinal))
                    LogService.LogWarning($"{pair.Key} 线的根节点 {rootId} 实际属于 {root.line} 线。");
                if (root.requires.Count > 0 || root.requires_any.Count > 0)
                    LogService.LogWarning($"{pair.Key} 线的根节点 {rootId} 带有前置条件，根节点应当没有前置。");
            }
            if (pair.Value.root_nodes.Count == 0)
                LogService.LogWarning($"{pair.Key} 线没有配置 root_nodes，该线文化开局会是完全空白的树。");
            else if (!TryGetRootRegime(pair.Key, out _))
                LogService.LogWarning($"{pair.Key} 线的根节点没有声明 regime，该线文化的初始政体只能退回" +
                                      "CultureRule.jsonc 里的 setting.regime。");
        }

        foreach (string line in Trees.Keys)
        {
            foreach (string feature in GetConstitutionRequiredFeatures(line)
                         .Where(feature => !GetNodesWithFeature(feature).Any()))
                LogService.LogWarning($"{line} 线立宪需要制度特性 {feature}，但没有任何节点提供它，该线将无法立宪。");
        }

        if (Trees.Count == 0) LogService.LogWarning("一条制度线都没加载到，制度窗口会是空的。");
        else if (!HasLine(Global.default_line))
            LogService.LogWarning($"Settings.json 里的 default_line = {Global.default_line} 不存在，" +
                                  $"兜底线改用 {(Lines.Count > 0 ? Lines[0] : "(无)")}。");
    }

    // requires(全部满足) 与 requires_any(任一满足) 合在一起：用于连线、校验等只关心"有哪些前置"的场合
    public static IEnumerable<string> GetAllPrerequisites(InstitutionNodeConfig node) =>
        node == null ? Enumerable.Empty<string>() : node.requires.Concat(node.requires_any).Distinct();

    // 同一条线里只给部分文化的节点(cultures / exclude_cultures / requires_traits / exclude_traits，见 InstitutionNodeConfig)
    public static bool FitsCulture(InstitutionNodeConfig node, string culture)
    {
        if (node == null) return false;
        if (node.cultures.Count > 0 && !node.cultures.Contains(culture)) return false;
        if (node.exclude_cultures.Contains(culture)) return false;
        if (node.exclude_traits.Any(trait => culture.HasPoliticalTrait(trait))) return false;
        return node.requires_traits.Count == 0 || node.requires_traits.Any(trait => culture.HasPoliticalTrait(trait));
    }

    public static bool ArePrerequisitesMet(InstitutionNodeConfig node, Func<string, bool> isEnacted)
    {
        if (node == null) return false;
        return node.requires.All(isEnacted) &&
               (node.requires_any.Count == 0 || node.requires_any.Any(isEnacted));
    }

    // 缺少的前置：必需的逐项列出；"任一满足"的一组如果一个都没有，合成一项"A或B"
    public static List<List<string>> GetMissingPrerequisites(InstitutionNodeConfig node, Func<string, bool> isEnacted)
    {
        var result = new List<List<string>>();
        if (node == null) return result;
        foreach (string required in node.requires.Where(required => !isEnacted(required)))
            result.Add(new List<string> { required });
        if (node.requires_any.Count > 0 && !node.requires_any.Any(isEnacted))
            result.Add(node.requires_any.ToList());
        return result;
    }

    public static bool TryParseRegime(string value, out RegimeType regime)
    {
        return Enum.TryParse(value, true, out regime) && Enum.IsDefined(typeof(RegimeType), regime);
    }

    // 该节点声明的政体形态；没声明就返回 false
    public static bool TryGetNodeRegime(InstitutionNodeConfig node, out RegimeType regime)
    {
        regime = default;
        return node != null && !string.IsNullOrWhiteSpace(node.regime) &&
               TryParseRegime(node.regime, out regime);
    }

    // 一条线的初始政体 = 它根节点声明的政体。多个根节点时取第一个声明了政体的。
    public static bool TryGetRootRegime(string line, out RegimeType regime)
    {
        regime = default;
        foreach (string rootId in GetRootNodes(line))
        {
            if (TryGetNodeRegime(Get(rootId), out regime)) return true;
        }
        return false;
    }

    private static bool HasCycle(string nodeId, HashSet<string> visiting, HashSet<string> visited)
    {
        if (visited.Contains(nodeId)) return false;
        if (!visiting.Add(nodeId)) return true;
        if (Definitions.TryGetValue(nodeId, out InstitutionNodeConfig node))
        {
            foreach (string required in GetAllPrerequisites(node))
            {
                if (Definitions.ContainsKey(required) && HasCycle(required, visiting, visited)) return true;
            }
        }
        visiting.Remove(nodeId);
        visited.Add(nodeId);
        return false;
    }

    public static InstitutionNodeConfig Get(string id)
    {
        return !string.IsNullOrWhiteSpace(id) && Definitions.TryGetValue(id, out InstitutionNodeConfig node) &&
               IsValid(node)
            ? node
            : null;
    }

    public static bool IsValid(InstitutionNodeConfig node) =>
        node != null && !string.IsNullOrWhiteSpace(node.id) && !InvalidNodes.Contains(node.id);

    public static InstitutionTreeConfig GetTree(string line) =>
        !string.IsNullOrWhiteSpace(line) && Trees.TryGetValue(line, out InstitutionTreeConfig tree) ? tree : null;

    public static IReadOnlyList<string> GetRootNodes(string line) =>
        GetTree(line)?.root_nodes ?? (IReadOnlyList<string>)Array.Empty<string>();

    public static string GetLineNameKey(string line)
    {
        InstitutionTreeConfig tree = GetTree(line);
        return string.IsNullOrWhiteSpace(tree?.name_key)
            ? $"institution_line_{(line ?? "").ToLower()}"
            : tree.name_key;
    }

    // 一条线的全部节点，按等级、分支、id 稳定排序（树状图布点直接吃这个顺序）
    // 结果按线缓存(只读包装，调用方改不了)：节点表、节点的线/等级/分支、禁用名单只在 Load 里变，Load 时清空。
    // 以前每问一回都把全部节点筛一遍再排序，制度接触年结里一个外来节点就问一回(年度扫描·制度接触 单次几百毫秒)
    private static readonly Dictionary<string, IReadOnlyList<InstitutionNodeConfig>> LineCache = new(StringComparer.Ordinal);
    private static readonly object LineCacheLock = new();

    public static IReadOnlyList<InstitutionNodeConfig> GetForLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return Array.Empty<InstitutionNodeConfig>();
        lock (LineCacheLock)
        {
            if (LineCache.TryGetValue(line, out IReadOnlyList<InstitutionNodeConfig> cached)) return cached;
            IReadOnlyList<InstitutionNodeConfig> built = Definitions.Values
                .Where(node => IsValid(node) && string.Equals(node.line, line, StringComparison.Ordinal))
                .OrderBy(node => node.advancement)
                .ThenBy(node => node.branch, StringComparer.Ordinal)
                .ThenBy(node => node.id, StringComparer.Ordinal)
                .ToList().AsReadOnly();
            LineCache[line] = built;
            return built;
        }
    }
}
