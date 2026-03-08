using System.Text;
using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowTweak : Resource
{
    public Twk TwkData { get; private set; } = new();
    public List<DecisionTree> DecisionTrees { get; private set; } = new();
    public List<AI1Template> AI1Templates { get; private set; } = new();
    public List<CombatFileSetTemplate> CombatFileSets { get; private set; } = new();

    /// Extract template type from TWK resource name (e.g., "TWK_AI1_021" → "AI1")
    public string? TemplateType
    {
        get
        {
            var name = Metadata.Name;
            if (!name.StartsWith("TWK_")) return null;
            var lastUnderscore = name.LastIndexOf('_');
            if (lastUnderscore <= 4) return null;
            return name.Substring(4, lastUnderscore - 4);
        }
    }

    /// Extract template index from TWK resource name (e.g., "TWK_AI1_021" → 21)
    public int? TemplateIndex
    {
        get
        {
            var name = Metadata.Name;
            var lastUnderscore = name.LastIndexOf('_');
            if (lastUnderscore < 0 || lastUnderscore >= name.Length - 1) return null;
            if (int.TryParse(name.Substring(lastUnderscore + 1), out var idx)) return idx;
            return null;
        }
    }

    public static GowTweak CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "TWK");
        var tweak = new GowTweak
        {
            TwkData = Twk.Parse(buf)
        };

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
        }

        tweak.DecisionTrees = FindAndParseDecisionTrees(tweak.TwkData.Root);
        tweak.AI1Templates = FindAndParseTemplates(tweak.TwkData.Root, AI1Template.ParseFromTwkNode);
        tweak.CombatFileSets = FindAndParseTemplates(tweak.TwkData.Root, CombatFileSetTemplate.ParseFromTwkNode);

        if (ParseLog.IsEnabled && tweak.DecisionTrees.Count > 0)
        {
            var sb = new StringBuilder();
            foreach (var tree in tweak.DecisionTrees)
            {
                sb.Append(tree.Dump());
                sb.AppendLine();
            }
            ParseLog.WriteLog("decision_tree_dump.txt", sb.ToString());
        }

        tweak.Metadata.Type = "GowTweak";
        return tweak;
    }

    private static List<DecisionTree> FindAndParseDecisionTrees(TwkNode root)
    {
        var trees = new List<DecisionTree>();
        FindDTreNodes(root, trees);
        return trees;
    }

    private static void FindDTreNodes(TwkNode node, List<DecisionTree> trees)
    {
        var dtChild = node.FindChild("DecisionTree");
        if (dtChild?.Value != null)
        {
            try
            {
                var tree = DecisionTree.ParseFromTwkNode(node);
                if (tree != null)
                {
                    trees.Add(tree);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"WARNING: Failed to parse DecisionTree: {ex.Message}");
            }
        }

        foreach (var child in node.Children)
        {
            FindDTreNodes(child, trees);
        }
    }

    /// Generic template finder — walks TwkNode tree trying to parse each directory node.
    /// Uses "Instance Name" as marker for template instances.
    private static List<T> FindAndParseTemplates<T>(TwkNode root, Func<TwkNode, T?> parser) where T : class
    {
        var results = new List<T>();
        FindTemplateNodes(root, parser, results);
        return results;
    }

    private static void FindTemplateNodes<T>(TwkNode node, Func<TwkNode, T?> parser, List<T> results) where T : class
    {
        if (node.FindChild("Instance Name") != null)
        {
            try
            {
                var result = parser(node);
                if (result != null)
                {
                    results.Add(result);
                }
            }
            catch
            {
                // Parsing failed — node likely not the right template type
            }
        }

        foreach (var child in node.Children)
        {
            if (child.IsDirectory)
            {
                FindTemplateNodes(child, parser, results);
            }
        }
    }
}
