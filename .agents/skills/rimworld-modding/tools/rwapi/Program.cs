// rwapi — RimWorld mod API extractor / query tool / version-diff comparator
//
// Purpose: provide a **grep-exact local source of API truth** for the task "an AI writes a
//         RimWorld mod", so the model never invents signatures from memory.
//
// Design constraints (established by measurement — do not change casually):
//  1. The game ships no API documentation, so the only reliable source is the game's own
//     assembly. It lives in a platform-specific managed directory:
//       Windows: <RimWorld>/RimWorldWin64_Data/Managed/Assembly-CSharp.dll
//       macOS:   <RimWorld>.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll
//       Linux:   <RimWorld>/RimWorldLinux_Data/Managed/Assembly-CSharp.dll
//     On macOS the game is inside a .app bundle, so the assemblies are not next to the binary.
//  2. The compile reference is the NuGet package Krafs.Rimworld.Ref (net472 reference
//     assembly, method bodies stripped) — this is what the csproj compiles against.
//  3. The compile reference and the game assembly disagree: members get renamed and removed
//     between them, so "compiles" != "runs". Both must be queryable, and `./rwapi.sh diff`
//     reports the difference.
//  4. No decompiler is required (or assumed to exist). Read metadata directly via
//     System.Reflection.Metadata and decode signatures ourselves.
//
// Paths come from the RW_REF_DLL / RW_GAME_DLL environment variables, resolved by
// tools/rwapi.sh. Nothing here is machine-specific.
//
// See --help.

using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

// ---------------------------------------------------------------- 签名解码

/// <summary>把 ECMA-335 签名 blob 解码成 C# 风格的类型字符串。</summary>
internal sealed class TypeNameProvider : ISignatureTypeProvider<string, GenericContext>, ICustomAttributeTypeProvider<string>
{
    private readonly MetadataReader _md;
    public TypeNameProvider(MetadataReader md) => _md = md;

    public string GetPrimitiveType(PrimitiveTypeCode c) => c switch
    {
        PrimitiveTypeCode.Boolean => "bool",
        PrimitiveTypeCode.Byte => "byte",
        PrimitiveTypeCode.Char => "char",
        PrimitiveTypeCode.Double => "double",
        PrimitiveTypeCode.Int16 => "short",
        PrimitiveTypeCode.Int32 => "int",
        PrimitiveTypeCode.Int64 => "long",
        PrimitiveTypeCode.IntPtr => "IntPtr",
        PrimitiveTypeCode.Object => "object",
        PrimitiveTypeCode.SByte => "sbyte",
        PrimitiveTypeCode.Single => "float",
        PrimitiveTypeCode.String => "string",
        PrimitiveTypeCode.TypedReference => "TypedReference",
        PrimitiveTypeCode.UInt16 => "ushort",
        PrimitiveTypeCode.UInt32 => "uint",
        PrimitiveTypeCode.UInt64 => "ulong",
        PrimitiveTypeCode.UIntPtr => "UIntPtr",
        PrimitiveTypeCode.Void => "void",
        _ => "?prim" + c,
    };

    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte rawTypeKind)
    {
        var td = r.GetTypeDefinition(h);
        var name = r.GetString(td.Name);
        var ns = r.GetString(td.Namespace);
        var declHandle = td.GetDeclaringType();
        if (!declHandle.IsNil)
            return GetTypeFromDefinition(r, declHandle, 0) + "+" + name;
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte rawTypeKind)
    {
        var tr = r.GetTypeReference(h);
        var name = r.GetString(tr.Name);
        var ns = tr.Namespace.IsNil ? "" : r.GetString(tr.Namespace);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    public string GetTypeFromSpecification(MetadataReader r, GenericContext ctx, TypeSpecificationHandle h, byte rawTypeKind)
        => r.GetTypeSpecification(h).DecodeSignature(this, ctx);

    public string GetSZArrayType(string elementType) => elementType + "[]";
    public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', Math.Max(0, shape.Rank - 1)) + "]";
    public string GetByReferenceType(string elementType) => "ref " + elementType;
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetPinnedType(string elementType) => "pinned " + elementType;
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments)
    {
        var tick = genericType.LastIndexOf('`');
        if (tick > 0) genericType = genericType[..tick];
        return genericType + "<" + string.Join(", ", typeArguments) + ">";
    }
    public string GetGenericMethodParameter(GenericContext ctx, int index) => ctx?.MethodParam(index) ?? ("!!" + index);
    public string GetGenericTypeParameter(GenericContext ctx, int index) => ctx?.TypeParam(index) ?? ("!" + index);
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType + (modifier.EndsWith("IsVolatile") ? " volatile" : "");
    public string GetFunctionPointerType(MethodSignature<string> signature) => "delegate*";
    public string GetSystemType() => "Type";
    public bool IsSystemType(string type) => type is "Type";
    public string GetTypeFromSerializedName(string name) => name;
    public PrimitiveTypeCode GetUnderlyingEnumType(string type) => PrimitiveTypeCode.Int32;
}

internal sealed record GenericContext(string[] TypeParams, string[] MethodParams)
{
    public string TypeParam(int i) => i < TypeParams.Length ? TypeParams[i] : "T" + i;
    public string MethodParam(int i) => i < MethodParams.Length ? MethodParams[i] : "M" + i;
    public static readonly GenericContext Empty = new([], []);
}

// ---------------------------------------------------------------- 访问性判定

internal static class Accessibility
{
    public static string Describe(TypeAttributes a) => (a & TypeAttributes.VisibilityMask) switch
    {
        TypeAttributes.Public => "public",
        TypeAttributes.NotPublic => "internal",
        TypeAttributes.NestedPublic => "public",
        TypeAttributes.NestedPrivate => "private",
        TypeAttributes.NestedFamily => "protected",
        TypeAttributes.NestedAssembly => "internal",
        TypeAttributes.NestedFamORAssem => "protected internal",
        TypeAttributes.NestedFamANDAssem => "private protected",
        _ => "internal",
    };

    public static string Describe(MethodAttributes a) => (a & MethodAttributes.MemberAccessMask) switch
    {
        MethodAttributes.Public => "public",
        MethodAttributes.Private => "private",
        MethodAttributes.Family => "protected",
        MethodAttributes.Assembly => "internal",
        MethodAttributes.FamORAssem => "protected internal",
        MethodAttributes.FamANDAssem => "private protected",
        _ => "private",
    };

    public static string Describe(FieldAttributes a) => (a & FieldAttributes.FieldAccessMask) switch
    {
        FieldAttributes.Public => "public",
        FieldAttributes.Private => "private",
        FieldAttributes.Family => "protected",
        FieldAttributes.Assembly => "internal",
        FieldAttributes.FamORAssem => "protected internal",
        FieldAttributes.FamANDAssem => "private protected",
        _ => "private",
    };

    public static bool IsCompilerGenerated(string name) =>
        name.Contains('<') || name.StartsWith("__", StringComparison.Ordinal);

    /// <summary>模组开发者能碰的：public 或 protected（含 internal 不算，Verse 里internal 巨多，噪声大）。</summary>
    public static bool IsModRelevant(TypeAttributes a) =>
        a.HasFlag(TypeAttributes.Public) ||
        a.HasFlag(TypeAttributes.NestedPublic) ||
        a.HasFlag(TypeAttributes.NestedFamily) ||
        a.HasFlag(TypeAttributes.NestedFamORAssem);

    public static bool IsModRelevant(MethodAttributes a) => !a.HasFlag(MethodAttributes.Private);
    public static bool IsModRelevant(FieldAttributes a) => !a.HasFlag(FieldAttributes.Private);
}

// ---------------------------------------------------------------- 程序集读取

internal sealed class Asm : IDisposable
{
    public required PEReader Pe { get; init; }
    public required MetadataReader Md { get; init; }
    public required string Path { get; init; }
    public required string Sha { get; init; }
    public required long Size { get; init; }
    public string Version { get; init; } = "?";

    public void Dispose() => Pe.Dispose();

    public static Asm Open(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = Convert.ToHexString(sha.ComputeHash(bytes))[..16].ToLowerInvariant();
        var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        var ad = md.GetAssemblyDefinition();
        var v = ad.Version;
        return new Asm
        {
            Pe = pe,
            Md = md,
            Path = path,
            Sha = hash,
            Size = bytes.LongLength,
            Version = v is null ? "?" : v.ToString(),
        };
    }

    public string TypeName(TypeDefinitionHandle h)
    {
        var td = Md.GetTypeDefinition(h);
        var name = Md.GetString(td.Name);
        var ns = Md.GetString(td.Namespace);
        var decl = td.GetDeclaringType();
        if (!decl.IsNil) return TypeName(decl) + "+" + name;
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    /// <summary>EntityHandle 可能是 TypeDefinition/TypeReference/TypeSpecification，三种都要能解析成名字。</summary>
    public static string ResolveEntityName(MetadataReader md, TypeNameProvider p, EntityHandle h)
    {
        if (h.IsNil) return "";
        return h.Kind switch
        {
            HandleKind.TypeDefinition => p.GetTypeFromDefinition(md, (TypeDefinitionHandle)h, 0),
            HandleKind.TypeReference => p.GetTypeFromReference(md, (TypeReferenceHandle)h, 0),
            HandleKind.TypeSpecification => p.GetTypeFromSpecification(md, GenericContext.Empty, (TypeSpecificationHandle)h, 0),
            _ => "?",
        };
    }
}

// ---------------------------------------------------------------- 成员导出

internal sealed record MemberRow(
    string Accessibility,
    string Kind,          // field / method / property / event
    string Name,
    string Signature,     // 完整可读签名
    string Doc,           // XML 文档摘要（若有）
    string Extra);        // static / const / abstract / obsolete 等

internal sealed class Exporter
{
    private readonly Asm _asm;
    private readonly TypeNameProvider _p;

    public Exporter(Asm asm) { _asm = asm; _p = new TypeNameProvider(asm.Md); }

    public List<MemberRow> Fields(TypeDefinition td, string typeName)
    {
        var list = new List<MemberRow>();
        foreach (var fh in td.GetFields())
        {
            var f = _asm.Md.GetFieldDefinition(fh);
            var name = _asm.Md.GetString(f.Name);
            if (Accessibility.IsCompilerGenerated(name)) continue;
            if (!Accessibility.IsModRelevant(f.Attributes)) continue;

            string sig;
            try { sig = f.DecodeSignature(_p, GenericContext.Empty); }
            catch { sig = "?"; }

            var acc = Accessibility.Describe(f.Attributes);
            var mods = new List<string>();
            if (f.Attributes.HasFlag(FieldAttributes.Static)) mods.Add("static");
            if (f.Attributes.HasFlag(FieldAttributes.InitOnly)) mods.Add("readonly");
            if (f.Attributes.HasFlag(FieldAttributes.Literal)) { mods.Remove("static"); mods.Add("const"); }
            list.Add(new MemberRow(acc, "field", name, sig, "", string.Join(" ", mods)));
        }
        return list;
    }

    public List<MemberRow> Methods(TypeDefinition td, string[] typeParams, string[] methodParams)
    {
        var list = new List<MemberRow>();
        foreach (var mh in td.GetMethods())
        {
            var m = _asm.Md.GetMethodDefinition(mh);
            var name = _asm.Md.GetString(m.Name);
            if (Accessibility.IsCompilerGenerated(name)) continue;
            if (!Accessibility.IsModRelevant(m.Attributes)) continue;

            MethodSignature<string> sig;
            try { sig = m.DecodeSignature(_p, new GenericContext(typeParams, methodParams)); }
            catch { continue; }

            var acc = Accessibility.Describe(m.Attributes);
            var mods = new List<string>();
            if (m.Attributes.HasFlag(MethodAttributes.Static)) mods.Add("static");
            if (m.Attributes.HasFlag(MethodAttributes.Abstract)) mods.Add("abstract");
            else if (m.Attributes.HasFlag(MethodAttributes.Virtual) && !m.Attributes.HasFlag(MethodAttributes.NewSlot)) mods.Add("override");
            else if (m.Attributes.HasFlag(MethodAttributes.Virtual) && m.Attributes.HasFlag(MethodAttributes.NewSlot)) mods.Add("virtual");

            var gp = new List<string>();
            var gps = m.GetGenericParameters();
            if (gps.Count > 0)
            {
                var names = new List<string>();
                foreach (var g in gps) names.Add(_asm.Md.GetString(_asm.Md.GetGenericParameter(g).Name));
                gp.Add("<" + string.Join(", ", names) + ">");
            }
            var ps = new List<string>();
            var pnames = new Dictionary<int, string>();
            foreach (var ph in m.GetParameters())
            {
                var p = _asm.Md.GetParameter(ph);
                if (p.SequenceNumber > 0) pnames[p.SequenceNumber - 1] = _asm.Md.GetString(p.Name);
            }
            for (int i = 0; i < sig.ParameterTypes.Length; i++)
                ps.Add(sig.ParameterTypes[i] + (pnames.TryGetValue(i, out var pn) ? " " + pn : ""));
            if (sig.GenericParameterCount > 0) gp.Insert(0, "<" + string.Join(", ", Enumerable.Range(0, sig.GenericParameterCount).Select(i => "M" + i)) + ">");

            var ret = sig.ReturnType == "void" ? "" : sig.ReturnType + " ";
            var virt = m.Attributes.HasFlag(MethodAttributes.Virtual)
                ? (m.Attributes.HasFlag(MethodAttributes.NewSlot) && !m.Attributes.HasFlag(MethodAttributes.Abstract) ? "virtual " : "override ")
                : "";
            list.Add(new MemberRow(acc, "method", name, $"{ret}{virt}{name}{string.Join("", gp)}({string.Join(", ", ps)})", "", string.Join(" ", mods)));
        }
        return list;
    }

    public List<MemberRow> Properties(TypeDefinition td, string[] typeParams, List<MemberRow> methods)
    {
        var list = new List<MemberRow>();
        foreach (var ph in td.GetProperties())
        {
            var p = _asm.Md.GetPropertyDefinition(ph);
            var name = _asm.Md.GetString(p.Name);
            if (Accessibility.IsCompilerGenerated(name)) continue;
            var accs = p.GetAccessors();
            string acc = "public";
            if (!accs.Getter.IsNil && Accessibility.IsModRelevant(_asm.Md.GetMethodDefinition(accs.Getter).Attributes)) acc = Accessibility.Describe(_asm.Md.GetMethodDefinition(accs.Getter).Attributes);
            else if (!accs.Setter.IsNil && Accessibility.IsModRelevant(_asm.Md.GetMethodDefinition(accs.Setter).Attributes)) acc = Accessibility.Describe(_asm.Md.GetMethodDefinition(accs.Setter).Attributes);
            else continue;

            string sig = "?";
            var mods = new List<string>();
            var getter = methods.FirstOrDefault(x => x.Name == "get_" + name);
            if (getter is not null)
            {
                // 从 "Type get_Name()" 抽出 Type
                var s = getter.Signature;
                var idx = s.IndexOf(" get_", StringComparison.Ordinal);
                if (idx > 0) sig = s[..idx];
                if (getter.Extra.Contains("static")) mods.Add("static");
                if (getter.Extra.Contains("abstract")) mods.Add("abstract");
                else if (getter.Extra.Contains("override")) mods.Add("override");
                else if (getter.Extra.Contains("virtual")) mods.Add("virtual");
            }
            var idxAcc = "{ ";
            if (!accs.Getter.IsNil) idxAcc += "get; ";
            if (!accs.Setter.IsNil) idxAcc += "set; ";
            idxAcc += "}";
            list.Add(new MemberRow(acc, "property", name, $"{sig} {name}{idxAcc}{idxAcc}", "", string.Join(" ", mods)));
        }
        return list;
    }
}

// ---------------------------------------------------------------- 输出格式

internal static class Fmt
{
    public static string FileSafe(string typeName) =>
        typeName.Replace('+', '_').Replace('<', '_').Replace('>', '_').Replace(',', '_').Replace(' ', '_').Replace("`", "_");

    public static string MdEscape(string s) => s.Replace("|", "\\|");
}

// ---------------------------------------------------------------- 主程序

internal static class Program
{
    // Compile-reference assembly: the Krafs.Rimworld.Ref NuGet package. The .sh wrapper
    // normally resolves and passes this explicitly; these defaults exist so the binary is
    // usable standalone. No machine-specific paths here.
    private static readonly string RefDll =
        Environment.GetEnvironmentVariable("RW_REF_DLL") ?? "";

    private static readonly string GameDll =
        Environment.GetEnvironmentVariable("RW_GAME_DLL") ?? "";

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0) { Help(); return 1; }
        try
        {
            return args[0] switch
            {
                "dump" => CmdDump(args),
                "diff" => CmdDiff(args),
                "find" => CmdFind(args),
                "type" => CmdType(args),
                "stats" => CmdStats(args),
                "--help" or "-h" or "help" => Help(),
                _ => Unknown(args[0]),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("rwapi error: " + ex.Message);
            return 2;
        }
    }

    private static int Unknown(string c) { Console.Error.WriteLine($"unknown command: {c}"); Help(); return 1; }

    private static int Help()
    {
        Console.WriteLine(
"""
rwapi — RimWorld mod API extractor (knowledge base build tool)

Commands:
  dump  <dll> <outdir> [--ref]      export all types as sharded markdown + INDEX.md
                                    --ref marks the dll as the "compile reference"
                                    (recorded in the front-matter)
  diff  <dllA> <dllB>                compare the public API of two assemblies and list differences
  find  <dll> <keyword> [limit]      search type/member names, print located results
                                    (so an agent can jump straight to the definition)
  type  <dll> <full type name>       print one type's full API (to stdout, not to disk)
  stats <dll>                       print assembly statistics

Paths:
  RW_REF_DLL   compile reference   (Krafs.Rimworld.Ref, from the NuGet package cache)
  RW_GAME_DLL  runtime truth       (the game's own Assembly-CSharp.dll)
  Both are resolved by tools/rwapi.sh, which auto-detects them per platform.
""".Replace("{RefDll}", RefDll).Replace("{GameDll}", GameDll));
        return 0;
    }

    // ---------------- dump

    private static int CmdDump(string[] args)
    {
        var dll = args.Length > 1 ? args[1] : RefDll;
        var outDir = args.Length > 2 ? args[2] : "api";
        var isRef = args.Contains("--ref");
        if (!File.Exists(dll)) { Console.Error.WriteLine($"DLL not found: {dll}"); return 2; }

        using var asm = Asm.Open(dll);
        Directory.CreateDirectory(outDir);
        var typesDir = Path.Combine(outDir, "types");
        Directory.CreateDirectory(typesDir);

        var exp = new Exporter(asm);
        var p = new TypeNameProvider(asm.Md);
        var index = new List<(string Type, string Kind, string BaseName, string Summary, string File)>();
        var skipped = 0;

        foreach (var tdh in asm.Md.TypeDefinitions)
        {
            var td = asm.Md.GetTypeDefinition(tdh);
            var attrs = td.Attributes;
            string ns;
            try { ns = asm.Md.GetString(td.Namespace); } catch { ns = ""; }
            if (ns.StartsWith("<", StringComparison.Ordinal)) { skipped++; continue; }
            if (!Accessibility.IsModRelevant(attrs)) { skipped++; continue; }

            string typeName;
            try { typeName = asm.TypeName(tdh); } catch { skipped++; continue; }
            if (Accessibility.IsCompilerGenerated(typeName)) { skipped++; continue; }

            var tps = new List<string>();
            foreach (var g in td.GetGenericParameters()) tps.Add(asm.Md.GetString(asm.Md.GetGenericParameter(g).Name));
            var tpsArr = tps.ToArray();

            string baseName = "";
            try { baseName = Asm.ResolveEntityName(asm.Md, p, td.BaseType); } catch { }

            var methods = exp.Methods(td, tpsArr, []);
            var fields = exp.Fields(td, typeName);
            var props = exp.Properties(td, tpsArr, methods);

            var kind = attrs.HasFlag(TypeAttributes.Interface) ? "interface"
                : baseName == "System.Enum" ? "enum"
                : baseName == "System.ValueType" ? "struct"
                : baseName == "System.MulticastDelegate" ? "delegate"
                : "class";

            var sb = new StringBuilder();
            sb.Append("---").Append('\n');
            sb.Append("type: ").Append(typeName).Append('\n');
            sb.Append("kind: ").Append(kind).Append('\n');
            sb.Append("accessibility: ").Append(Accessibility.Describe(attrs)).Append('\n');
            if (baseName != "") sb.Append("base: ").Append(baseName).Append('\n');
            if (tpsArr.Length > 0) sb.Append("generic: <").Append(string.Join(", ", tpsArr)).Append(">\n");
            sb.Append("namespace: ").Append(string.IsNullOrEmpty(ns) ? "(global)" : ns).Append('\n');
            sb.Append("source: ").Append(asm.Version).Append(asm.Sha).Append(isRef ? " (ref)" : " (game)").Append('\n');
            sb.Append("---").Append("\n\n");

            sb.Append("# ").Append(typeName).Append("\n\n");
            if (baseName != "") sb.Append("Inherits: `").Append(baseName).Append("`\n\n");

            if (fields.Count > 0)
            {
                sb.Append("## Fields\n\n");
                foreach (var f in fields.OrderBy(x => x.Name, StringComparer.Ordinal))
                    sb.Append("- `").Append(f.Accessibility).Append(' ').Append(f.Extra.Length > 0 ? f.Extra + " " : "").Append(f.Signature).Append(' ').Append(f.Name).Append("`\n");
                sb.Append('\n');
            }
            if (props.Count > 0)
            {
                sb.Append("## Properties\n\n");
                foreach (var f in props.OrderBy(x => x.Name, StringComparer.Ordinal))
                    sb.Append("- `").Append(f.Accessibility).Append(' ').Append(f.Extra.Length > 0 ? f.Extra + " " : "").Append(f.Signature).Append(' ').Append(f.Name).Append("`\n");
                sb.Append('\n');
            }
            if (methods.Count > 0)
            {
                sb.Append("## Methods\n\n");
                foreach (var f in methods.OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Signature, StringComparer.Ordinal))
                    sb.Append("- `").Append(f.Accessibility).Append(' ').Append(f.Extra.Length > 0 ? f.Extra + " " : "").Append(f.Signature).Append("`\n");
                sb.Append('\n');
            }

            var file = "types/" + Fmt.FileSafe(typeName) + ".md";
            File.WriteAllText(Path.Combine(outDir, file), sb.ToString(), Encoding.UTF8);

            string summary = baseName != "" && baseName != "System.Object" ? " : " + baseName : "";
            index.Add((typeName, kind, baseName, summary.Trim(), file));
        }

        index.Sort((a, b) => string.CompareOrdinal(a.Type, b.Type));
        var ix = new StringBuilder();
        ix.Append("# RimWorld API Index\n\n");
        ix.Append($"- Source: `{dll}`\n");
        ix.Append($"- AssemblyVersion: `{asm.Version}`  |  SHA256 (first 16): `{asm.Sha}`  |  {asm.Size:N0} bytes\n");
        ix.Append(isRef ? "- Role: **compile reference** (the Krafs.Rimworld.Ref reference assembly, method bodies stripped). It has known differences from the real game; **run `./rwapi.sh diff` for the current list rather than trusting numbers in docs**)\n"
                        : "- Role: **runtime truth** (the game's real assembly. This is what actually runs from Mods/)\n");
        ix.Append($"- Total types exported: **{index.Count:N0}** (plus {skipped} compiler-generated or non-public types skipped)\n");
        ix.Append("- Usage: grep here to locate a type → then read the matching `types/*.md` for the full signature. **Never write an API call from memory.**\n\n");

        var byNs = index.GroupBy(x => x.Type.Contains('.') ? x.Type[..x.Type.LastIndexOf('.')] : "(global)")
                        .OrderByDescending(g => g.Count());
        ix.Append("## Namespace distribution\n\n| Namespace | Types | Representative type |\n|---|---:|---|\n");
        foreach (var g in byNs)
        {
            var sample = string.Join(", ", g.Take(4).Select(x => "`" + x.Type + "`"));
            ix.Append($"| `{Fmt.MdEscape(g.Key)}` | {g.Count()} | {sample} |\n");
        }
        ix.Append("\n---\n\n## All types\n\n| Type | Kind | Base type | Details |\n|---|---|---|---|\n");
        foreach (var x in index)
            ix.Append($"| `{Fmt.MdEscape(x.Type)}` | {x.Kind} | {(x.BaseName != "" ? "`" + Fmt.MdEscape(x.BaseName) + "`" : "")} | [{x.File}]({x.File}) |\n");
        File.WriteAllText(Path.Combine(outDir, "INDEX.md"), ix.ToString(), Encoding.UTF8);

        Console.WriteLine($"export complete: {index.Count} types -> {outDir}/types/");
        Console.WriteLine($"index: {outDir}/INDEX.md");
        return 0;
    }

    // ---------------- find

    private static int CmdFind(string[] args)
    {
        var dll = args.Length > 1 ? args[1] : RefDll;
        var kw = args.Length > 2 ? args[2] : "";
        var limit = args.Length > 3 && int.TryParse(args[3], out var l) ? l : 40;
        if (!File.Exists(dll)) { Console.Error.WriteLine($"DLL not found: {dll}"); return 2; }
        if (kw.Length < 2) { Console.Error.WriteLine("keyword too short (at least 2 characters)"); return 1; }

        using var asm = Asm.Open(dll);
        var exp = new Exporter(asm);
        int hitTypes = 0, hitMembers = 0;

        foreach (var tdh in asm.Md.TypeDefinitions)
        {
            var td = asm.Md.GetTypeDefinition(tdh);
            if (!Accessibility.IsModRelevant(td.Attributes)) continue;
            string ns; try { ns = asm.Md.GetString(td.Namespace); } catch { continue; }
            if (ns.StartsWith("<", StringComparison.Ordinal)) continue;
            string typeName; try { typeName = asm.TypeName(tdh); } catch { continue; }
            if (Accessibility.IsCompilerGenerated(typeName)) continue;

            var tpsArr = td.GetGenericParameters().Select(g => asm.Md.GetString(asm.Md.GetGenericParameter(g).Name)).ToArray();
            var methods = exp.Methods(td, tpsArr, []);
            var fields = exp.Fields(td, typeName);
            var props = exp.Properties(td, tpsArr, methods);

            bool typeHit = typeName.Contains(kw, StringComparison.OrdinalIgnoreCase);
            var memberHits = methods.Concat(fields).Concat(props)
                .Where(m => m.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                         || m.Signature.Contains(kw, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (!typeHit && memberHits.Count == 0) continue;
            hitTypes++;

            Console.WriteLine();
            Console.WriteLine($"### {typeName}" + (typeHit ? "   [type name match]" : ""));
            foreach (var m in memberHits.Take(limit))
            {
                hitMembers++;
                // 属性会以 "get_X" 形式重复出现（getter 与 property 两条），这里只打一次
                if (m.Kind == "method" && m.Signature.Contains(" get_", StringComparison.Ordinal)) continue;
                Console.WriteLine($"  - {m.Accessibility} {m.Extra} {m.Signature}".Replace("  ", " ").Trim());
            }
            if (memberHits.Count > limit) Console.WriteLine($"  ... {memberHits.Count - limit} more matching members");
        }

        Console.WriteLine();
        Console.WriteLine($"--- {hitTypes} types matched, {hitMembers} member lines listed ({System.IO.Path.GetFileName(dll)}) ---");
        return 0;
    }

    // ---------------- type

    private static int CmdType(string[] args)
    {
        // 允许 `type "" Verse.Pawn`（空 dll = 用默认 ref）与 `type <dll> Verse.Pawn` 两种形式。
        // 空 dll 形式必须靠"中间参数是否为空"判定，不能靠 args.Length——两者长度相同。
        var dll = args.Length > 1 && !string.IsNullOrEmpty(args[1]) ? args[1] : RefDll;
        var typeName = args.Length > 2 && !string.IsNullOrEmpty(args[1]) ? args[2] : (args.Length > 1 ? args[1] : "");
        return TypeCore(dll, typeName);
    }

    private static int TypeCore(string dll, string typeName)
    {
        if (!File.Exists(dll)) { Console.Error.WriteLine($"DLL not found: {dll}"); return 2; }
        if (typeName.Length == 0) { Console.Error.WriteLine("give a fully-qualified type name, e.g. Verse.Pawn"); return 1; }

        using var asm = Asm.Open(dll);
        var exp = new Exporter(asm);
        foreach (var tdh in asm.Md.TypeDefinitions)
        {
            if (asm.TypeName(tdh) != typeName) continue;
            var td = asm.Md.GetTypeDefinition(tdh);
            var tpsArr = td.GetGenericParameters().Select(g => asm.Md.GetString(asm.Md.GetGenericParameter(g).Name)).ToArray();
            var p = new TypeNameProvider(asm.Md);
            var baseName = td.BaseType.IsNil ? "" : Asm.ResolveEntityName(asm.Md, p, td.BaseType);
            var methods = exp.Methods(td, tpsArr, []);
            var fields = exp.Fields(td, typeName);
            var props = exp.Properties(td, tpsArr, methods);

            Console.WriteLine($"# {typeName}");
            Console.WriteLine($"source {asm.Version}  sha:{asm.Sha}  |  {Accessibility.Describe(td.Attributes)}");
            if (baseName != "") Console.WriteLine($"inherits {baseName}");
            if (fields.Count > 0) { Console.WriteLine("\n## Fields"); foreach (var f in fields.OrderBy(x => x.Name, StringComparer.Ordinal)) Console.WriteLine($"  {f.Accessibility} {f.Extra} {f.Signature} {f.Name}"); }
            if (props.Count > 0) { Console.WriteLine("\n## Properties"); foreach (var f in props.OrderBy(x => x.Name, StringComparer.Ordinal)) Console.WriteLine($"  {f.Accessibility} {f.Extra} {f.Signature} {f.Name}"); }
            if (methods.Count > 0) { Console.WriteLine("\n## Methods"); foreach (var f in methods.OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Signature, StringComparer.Ordinal)) Console.WriteLine($"  {f.Accessibility} {f.Extra} {f.Signature}"); }
            return 0;
        }
        Console.Error.WriteLine($"type not found: {typeName}");
        Console.Error.WriteLine("hint: type names are namespace-qualified. Use `find` to locate one first.");
        return 1;
    }

    // ---------------- diff

    private static int CmdDiff(string[] args)
    {
        var a = args.Length > 1 ? args[1] : RefDll;
        var b = args.Length > 2 ? args[2] : GameDll;
        if (!File.Exists(a)) { Console.Error.WriteLine($"DLL not found: {a}"); return 2; }
        if (!File.Exists(b)) { Console.Error.WriteLine($"DLL not found: {b}"); return 2; }

        using var A = Asm.Open(a);
        using var B = Asm.Open(b);
        var mapA = Snap(A); var mapB = Snap(B);

        Console.WriteLine($"A = {a}");
        Console.WriteLine($"    v{A.Version} {A.Sha} {A.Size:N0}B");
        Console.WriteLine($"B = {b}");
        Console.WriteLine($"    v{B.Version} {B.Sha} {B.Size:N0}B");
        Console.WriteLine($"types: A={mapA.Count}  B={mapB.Count}   members: A={mapA.Values.Sum(x => x.Count)}  B={mapB.Values.Sum(x => x.Count)}");
        Console.WriteLine();

        // 编译器生成的噪声识别。
        //注意：**不能**用 Contains('<') 之类的粗暴判断——RimWorld API 里泛型（List<T>、IReadOnlyList<T>）
        // 极其常见，泛型参数名本身就带 <T>，会把真实 API 一起误杀。
        // 闭包类的特征是尖括号出现在类型名开头（嵌套在类型内），或含 >d__ / >b__ / >c__DisplayClass 这类生成器后缀。
        static bool TypeIsNoise(string typeName) =>
            typeName.StartsWith('<')
            || typeName.Contains(">d__", StringComparison.Ordinal)
            || typeName.Contains(">b__", StringComparison.Ordinal)
            || typeName.Contains(">c__DisplayClass", StringComparison.Ordinal);

        static bool MemberIsNoise(string sig) =>
            sig.Contains("<>c__DisplayClass", StringComparison.Ordinal)
            || sig.Contains(">d__", StringComparison.Ordinal)
            || sig.Contains(">b__", StringComparison.Ordinal);

        var onlyA = mapA.Keys.Except(mapB.Keys).Where(t => !TypeIsNoise(t)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var onlyB = mapB.Keys.Except(mapA.Keys).Where(t => !TypeIsNoise(t)).OrderBy(x => x, StringComparer.Ordinal).ToList();

        if (onlyA.Count > 0)
        {
            Console.WriteLine($"## [A only] {onlyA.Count} types --- risk: these do not exist in B (the real game); writing against A fails to compile or misbehaves at runtime");
            foreach (var t in onlyA) Console.WriteLine($"  - {t}  ({mapA[t].Count} members)");
        }
        if (onlyB.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"## [B only] {onlyB.Count} types --- invisible in A (the compile reference), so an agent cannot discover these capabilities");
            foreach (var t in onlyB) Console.WriteLine($"  - {t}  ({mapB[t].Count} members)");
        }

        var memberDiffs = new List<string>();
        foreach (var t in mapA.Keys.Intersect(mapB.Keys).OrderBy(x => x, StringComparer.Ordinal))
        {
            var sa = mapA[t].Where(x => !MemberIsNoise(x)).ToHashSet(StringComparer.Ordinal);
            var sb = mapB[t].Where(x => !MemberIsNoise(x)).ToHashSet(StringComparer.Ordinal);
            foreach (var x in sa.Except(sb).OrderBy(x => x, StringComparer.Ordinal)) memberDiffs.Add($"  {t}\n    A has / B lacks: {x}");
            foreach (var x in sb.Except(sa).OrderBy(x => x, StringComparer.Ordinal)) memberDiffs.Add($"  {t}\n    B has / A lacks: {x}");
        }
        if (memberDiffs.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"## Member-level differences: {memberDiffs.Count} (within same-named types)");
            foreach (var d in memberDiffs) Console.WriteLine(d);
        }

        var total = onlyA.Count + onlyB.Count + memberDiffs.Count;
        Console.WriteLine();
        Console.WriteLine($"=== Total differences: types {onlyA.Count + onlyB.Count} / members {memberDiffs.Count} / combined {total} ===");
        return 0;
    }

    private static Dictionary<string, HashSet<string>> Snap(Asm asm)
    {
        var exp = new Exporter(asm);
        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var tdh in asm.Md.TypeDefinitions)
        {
            var td = asm.Md.GetTypeDefinition(tdh);
            if (!Accessibility.IsModRelevant(td.Attributes)) continue;
            string ns; try { ns = asm.Md.GetString(td.Namespace); } catch { continue; }
            if (ns.StartsWith("<", StringComparison.Ordinal)) continue;
            string name; try { name = asm.TypeName(tdh); } catch { continue; }
            if (Accessibility.IsCompilerGenerated(name)) continue;

            var tpsArr = td.GetGenericParameters().Select(g => asm.Md.GetString(asm.Md.GetGenericParameter(g).Name)).ToArray();
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in exp.Fields(td, name)) set.Add($"field {f.Signature} {f.Name}");
            var methods = exp.Methods(td, tpsArr, []);
            foreach (var m in methods) set.Add($"method {m.Signature}");
            foreach (var pr in exp.Properties(td, tpsArr, methods)) set.Add($"prop {pr.Signature}");
            map[name] = set;
        }
        return map;
    }

    // ---------------- stats

    private static int CmdStats(string[] args)
    {
        var dll = args.Length > 1 ? args[1] : RefDll;
        using var asm = Asm.Open(dll);
        var map = Snap(asm);
        Console.WriteLine($"file:{dll}");
        Console.WriteLine($"size:   {asm.Size:N0} bytes");
        Console.WriteLine($"AssemblyVersion: {asm.Version}");
        Console.WriteLine($"SHA256 (first 16): {asm.Sha}");
        Console.WriteLine($"relevant types:   {map.Count:N0}");
        Console.WriteLine($"relevant members: {map.Values.Sum(x => x.Count):N0}");
        Console.WriteLine();
        foreach (var g in map.GroupBy(x => x.Key.Contains('.') ? x.Key[..x.Key.LastIndexOf('.')] : "(global)").OrderByDescending(g => g.Count()).Take(20))
            Console.WriteLine($"{g.Count(),6}  {g.Key}");
        return 0;
    }
}
