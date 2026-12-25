using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace EzAccounting.Tests.Rules;

/// <summary>
/// 以語法樹檢查憲章規則。每個方法接收一段原始碼，回傳違規的位置與原因；空清單代表沒有違規。
/// </summary>
internal static partial class SourceRules
{
    private static readonly string[] MacOnlyPrograms =
        ["/usr/bin/", "/usr/sbin/", "/bin/", "/System/Library/", "/Library/", "osascript", "libobjc", ".framework/"];

    /// <summary>憲章原則 II：SQL 與資料庫連線只能出現在資料存取層。</summary>
    public static IReadOnlyList<string> SqlOutsideDataLayer(string path, string source) =>
        Check(path, source, node => node switch
        {
            UsingDirectiveSyntax or QualifiedNameSyntax or MemberAccessExpressionSyntax when IsDatabaseNamespace(node) => "直接使用資料庫套件",
            IdentifierNameSyntax { Identifier.ValueText: var name } when DatabaseType().IsMatch(name) => $"直接使用資料庫型別 {name}",
            LiteralExpressionSyntax or InterpolatedStringExpressionSyntax when SqlStatement().IsMatch(TextOf(node)) => "出現 SQL",
            _ => null,
        });

    /// <summary>憲章原則 II：SQL 必須參數化，不可用內插、相加或格式化組出來。</summary>
    public static IReadOnlyList<string> UnparameterizedSql(string path, string source) =>
        Check(path, source, node => node switch
        {
            InterpolatedStringExpressionSyntax text
                when text.Contents.OfType<InterpolationSyntax>().Any() && SqlStatement().IsMatch(TextOf(text)) => "以字串內插組出 SQL",
            BinaryExpressionSyntax binary
                when binary.IsKind(SyntaxKind.AddExpression) && ContainsSql(binary) => "以字串相加組出 SQL",
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Format" or "Concat" or "Join" or "Replace" } } call
                when ContainsSql(call) => "以字串函式組出 SQL",
            AssignmentExpressionSyntax assignment
                when IsCommandText(assignment.Left) && (!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) || !IsFixedText(assignment.Right)) =>
                "CommandText 不是固定字串",
            ObjectCreationExpressionSyntax { ArgumentList.Arguments: [var text, ..] } creation
                when DatabaseType().IsMatch(creation.Type.ToString()) && creation.Type.ToString().EndsWith("Command", StringComparison.Ordinal) && !IsFixedText(text.Expression) =>
                "CommandText 不是固定字串",
            _ => null,
        });

    /// <summary>憲章原則 III：帳務相關的各層不可使用浮點數。</summary>
    public static IReadOnlyList<string> FloatingPoint(string path, string source) =>
        Check(path, source, node => node switch
        {
            PredefinedTypeSyntax type when type.Keyword.IsKind(SyntaxKind.DoubleKeyword) || type.Keyword.IsKind(SyntaxKind.FloatKeyword) => "使用浮點數型別",
            IdentifierNameSyntax { Identifier.ValueText: "Double" or "Single" or "Half" } name when IsTypeName(name) => "使用浮點數型別",
            LiteralExpressionSyntax { Token.Value: double or float } => "使用浮點數常值",
            _ => null,
        });

    /// <summary>憲章原則 I：不可用 GUID 產生或轉換主鍵。</summary>
    public static IReadOnlyList<string> GuidUsage(string path, string source) =>
        Check(path, source, node => node is IdentifierNameSyntax { Identifier.ValueText: "Guid" } ? "使用 Guid，主鍵必須使用 Ulid" : null);

    /// <summary>規格 FR-018：介面以外的各層不可依賴 macOS 專屬功能。</summary>
    public static IReadOnlyList<string> PlatformSpecific(string path, string source) =>
        Check(path, source, node => node switch
        {
            AttributeSyntax attribute when LastName(attribute.Name) is "DllImport" or "LibraryImport" or "SupportedOSPlatform" => "使用原生函式或限定平台",
            IdentifierNameSyntax { Identifier.ValueText: "OperatingSystem" or "RuntimeInformation" or "OSPlatform" or "NativeLibrary" } => "依作業系統改變行為",
            IdentifierNameSyntax { Identifier.ValueText: "Process" or "ProcessStartInfo" } => "啟動外部程式",
            LiteralExpressionSyntax { Token.Value: string text } when MacOnlyPrograms.Any(text.Contains) => "使用 macOS 專屬的路徑或程式",
            _ => null,
        });

    private static List<string> Check(string path, string source, Func<SyntaxNode, string?> rule) =>
        [.. CSharpSyntaxTree.ParseText(source, path: path).GetRoot().DescendantNodes()
            .Select(node => (Node: node, Reason: rule(node)))
            .Where(result => result.Reason is not null)
            .Select(result => $"{path}:{result.Node.GetLocation().GetLineSpan().StartLinePosition.Line + 1} {result.Reason}")
            .Distinct()];

    private static bool IsDatabaseNamespace(SyntaxNode node)
    {
        var name = node is UsingDirectiveSyntax directive ? directive.Name?.ToString() : node.ToString();
        return name is not null
            && (name.StartsWith("Microsoft.Data", StringComparison.Ordinal)
                || name.StartsWith("System.Data", StringComparison.Ordinal)
                || name.StartsWith("SQLitePCL", StringComparison.Ordinal));
    }

    private static bool ContainsSql(SyntaxNode node) =>
        node.DescendantNodes().Any(child =>
            child is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax && SqlStatement().IsMatch(TextOf(child)));

    private static bool IsCommandText(ExpressionSyntax target) =>
        target is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CommandText" } or IdentifierNameSyntax { Identifier.ValueText: "CommandText" };

    /// <summary>固定字串，或原封不動使用的方法參數（例如升級腳本）；區域變數可能是拼接出來的，不算。</summary>
    private static bool IsFixedText(ExpressionSyntax expression)
    {
        if (expression is not IdentifierNameSyntax { Identifier.ValueText: var name })
        {
            return expression is LiteralExpressionSyntax;
        }

        var method = expression.Ancestors().FirstOrDefault(node => node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax);
        var parameters = method switch
        {
            BaseMethodDeclarationSyntax declaration => declaration.ParameterList.Parameters,
            LocalFunctionStatementSyntax function => function.ParameterList.Parameters,
            _ => default,
        };
        return parameters.Any(parameter => parameter.Identifier.ValueText == name)
            && !method!.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assignment => assignment.Left.ToString() == name);
    }

    private static string TextOf(SyntaxNode node) => node switch
    {
        LiteralExpressionSyntax { Token.Value: string text } => text,
        InterpolatedStringExpressionSyntax text => string.Concat(text.Contents.Select(part =>
            part is InterpolatedStringTextSyntax literal ? literal.TextToken.ValueText : "?")),
        _ => "",
    };

    private static bool IsTypeName(IdentifierNameSyntax name) =>
        name.Parent is not MemberAccessExpressionSyntax member || member.Expression == name;

    private static string LastName(NameSyntax name)
    {
        var text = name is QualifiedNameSyntax qualified ? qualified.Right.Identifier.ValueText : name.ToString();
        return text.EndsWith("Attribute", StringComparison.Ordinal) ? text[..^"Attribute".Length] : text;
    }

    [GeneratedRegex(
        @"^\s*(SELECT\s+.+|INSERT\s+(OR\s+\w+\s+)?INTO\s+.+|UPDATE\s+\S+\s+SET\s+.+|DELETE\s+FROM\s+.+|REPLACE\s+INTO\s+.+|WITH\s+\S+\s+AS\s*\(.+"
        + @"|(CREATE|ALTER|DROP)\s+(TEMP\s+|UNIQUE\s+)?(TABLE|INDEX|TRIGGER|VIEW)\b.*|PRAGMA\s+\w+.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SqlStatement();

    [GeneratedRegex("^(Sqlite|Db)(Connection|Command|DataReader|Transaction|Parameter)$")]
    private static partial Regex DatabaseType();
}
