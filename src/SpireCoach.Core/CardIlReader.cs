using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace SpireCoach.Core;

/// <summary>게임 어셈블리의 카드 클래스 하나에서 읽은 값.</summary>
/// <param name="Cost">기본 에너지 비용. 음수면 사용 불가 카드.</param>
/// <param name="XCost">true면 X 비용(남은 에너지를 모두 사용).</param>
/// <param name="Vars">설명문 자리표시자 이름 → 기본 수치(강화 전).</param>
/// <param name="Upgrade">강화하면 바뀌는 것(예: "Damage+2, cost-1, +Retain"). 읽지 못했으면 빈 문자열.</param>
public sealed record CardCode(int Cost, string Type, string Rarity, string Target, bool XCost,
    IReadOnlyDictionary<string, decimal> Vars, string Upgrade);

/// <summary>게임 어셈블리의 유물 클래스 하나에서 읽은 값.</summary>
/// <param name="Vars">설명문 자리표시자 이름 → 수치.</param>
public sealed record RelicCode(string Rarity, IReadOnlyDictionary<string, decimal> Vars);

/// <summary>
/// 게임을 실행하지 않고 <c>sts2.dll</c>의 메타데이터와 IL에서 카드·유물 수치와 카드풀·유물풀 구성을 읽는다.
/// 어셈블리를 로드하지 않으므로 게임 코드는 실행되지 않는다.
/// </summary>
public sealed class CardIlReader : IDisposable
{
    private const string CardsNamespace = "MegaCrit.Sts2.Core.Models.Cards";
    private const string PoolsNamespace = "MegaCrit.Sts2.Core.Models.CardPools";
    private const string CharactersNamespace = "MegaCrit.Sts2.Core.Models.Characters";
    private const string RelicsNamespace = "MegaCrit.Sts2.Core.Models.Relics";
    private const string RelicPoolsNamespace = "MegaCrit.Sts2.Core.Models.RelicPools";
    private const string RelicPoolSuffix = "RelicPool";

    private static readonly OpCode[] OneByte = new OpCode[256];
    private static readonly OpCode[] TwoByte = new OpCode[256];

    private readonly PEReader _pe;
    private readonly MetadataReader _md;

    static CardIlReader()
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var op = (OpCode)field.GetValue(null)!;
            if (op.Size == 1) OneByte[(byte)op.Value] = op;
            else TwoByte[(byte)op.Value] = op;
        }
    }

    public CardIlReader(string assemblyPath)
    {
        _pe = new PEReader(File.OpenRead(assemblyPath));
        _md = _pe.GetMetadataReader();
    }

    /// <summary>카드 클래스 이름 → 수치. 생성자에서 상수를 읽을 수 없는 클래스(추상 기반 등)는 빠진다.</summary>
    public Dictionary<string, CardCode> ReadCards()
    {
        var types = ReadEnum("CardType");
        var rarities = ReadEnum("CardRarity");
        var targets = ReadEnum("TargetType");
        var keywords = ReadEnum("CardKeyword");
        var cards = new Dictionary<string, CardCode>();

        foreach (var type in TypesIn(CardsNamespace))
        {
            // 생성자는 base(비용, 종류, 희귀도, 대상)을 상수로 호출한다.
            var args = new List<int>();
            foreach (var ins in Body(type, ".ctor"))
            {
                if (IntConst(ins) is int value) args.Add(value);
                else if (ins.Op == OpCodes.Call) break;
            }
            if (args.Count < 4) continue;

            bool xCost = Body(type, "get_HasEnergyCostX").Select(IntConst).FirstOrDefault(v => v is not null) == 1;
            cards[_md.GetString(type.Name)] = new CardCode(args[0],
                types.GetValueOrDefault(args[1], "Unknown"),
                rarities.GetValueOrDefault(args[2], "Unknown"),
                targets.GetValueOrDefault(args[3], "Unknown"),
                xCost, ReadVars(type), ReadUpgrade(type, keywords));
        }
        return cards;
    }

    /// <summary>유물 클래스 이름 → 희귀도와 수치.</summary>
    public Dictionary<string, RelicCode> ReadRelics()
    {
        var rarities = ReadEnum("RelicRarity");
        return TypesIn(RelicsNamespace).ToDictionary(
            type => _md.GetString(type.Name),
            type => new RelicCode(
                Body(type, "get_Rarity").Select(IntConst).FirstOrDefault(v => v is not null) is int rarity
                    ? rarities.GetValueOrDefault(rarity, "Unknown") : "Unknown",
                ReadVars(type)));
    }

    /// <summary>유물풀 이름(예: shared, event, ironclad) → 그 풀의 유물 클래스 이름들.</summary>
    public Dictionary<string, List<string>> ReadRelicPools()
    {
        var pools = new Dictionary<string, List<string>>();
        foreach (var type in TypesIn(RelicPoolsNamespace))
        {
            var name = _md.GetString(type.Name);
            var relics = Body(type, "GenerateAllRelics")
                .Where(i => i.Op == OpCodes.Call).Select(i => Method(i.Operand))
                .Where(m => m.Name == "Relic" && m.GenericArg is not null).Select(m => m.GenericArg!)
                .Distinct().ToList();
            if (name.EndsWith(RelicPoolSuffix) && relics.Count > 0)
                pools[name[..^RelicPoolSuffix.Length].ToLowerInvariant()] = relics;
        }
        return pools;
    }

    /// <summary>카드풀 제목(예: ironclad, colorless) → 그 풀의 카드 클래스 이름들.</summary>
    public Dictionary<string, List<string>> ReadPools()
    {
        var pools = new Dictionary<string, List<string>>();
        foreach (var type in TypesIn(PoolsNamespace))
        {
            var title = Body(type, "get_Title").Where(i => i.Op == OpCodes.Ldstr).Select(i => UserString(i.Operand)).FirstOrDefault();
            var cards = Body(type, "GenerateAllCards")
                .Where(i => i.Op == OpCodes.Call).Select(i => Method(i.Operand))
                .Where(m => m.Name == "Card" && m.GenericArg is not null).Select(m => m.GenericArg!)
                .Distinct().ToList();
            if (title is not null && cards.Count > 0) pools[title] = cards;
        }
        return pools;
    }

    /// <summary>캐릭터 클래스 이름들(예: Ironclad). 카드풀 제목과 대소문자 무시로 짝지어 쓴다.</summary>
    public List<string> ReadCharacters() => TypesIn(CharactersNamespace).Select(t => _md.GetString(t.Name)).ToList();

    public void Dispose() => _pe.Dispose();

    // 디코딩한 IL 명령 하나. Operand는 4바이트 이하 피연산자(토큰·정수), 없으면 0.
    private readonly record struct Instruction(OpCode Op, int Operand);

    private IEnumerable<TypeDefinition> TypesIn(string ns) => _md.TypeDefinitions
        .Select(_md.GetTypeDefinition)
        .Where(t => !t.IsNested && _md.GetString(t.Namespace) == ns);

    // 타입에서 이름이 같은 첫 메서드의 IL 전체. 본문이 없으면 빈 목록.
    private List<Instruction> Body(TypeDefinition type, string methodName)
    {
        var result = new List<Instruction>();
        foreach (var handle in type.GetMethods())
        {
            var method = _md.GetMethodDefinition(handle);
            if (_md.GetString(method.Name) != methodName || method.RelativeVirtualAddress == 0) continue;

            var il = _pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
            while (il.RemainingBytes > 0)
            {
                byte first = il.ReadByte();
                var op = first == 0xFE ? TwoByte[il.ReadByte()] : OneByte[first];
                int operand = 0;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI: operand = il.ReadSByte(); break;
                    case OperandType.ShortInlineVar: operand = il.ReadByte(); break;
                    case OperandType.InlineVar: operand = il.ReadUInt16(); break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: il.ReadInt64(); break;
                    case OperandType.InlineSwitch:
                        for (int n = il.ReadInt32(); n > 0; n--) il.ReadInt32();
                        break;
                    default: operand = il.ReadInt32(); break; // 토큰, int32, float32, 분기 대상
                }
                result.Add(new Instruction(op, operand));
            }
            break;
        }
        return result;
    }

    // ldc.i4 계열이면 그 정수 상수, 아니면 null.
    private static int? IntConst(Instruction ins)
    {
        short code = ins.Op.Value;
        if (code >= OpCodes.Ldc_I4_M1.Value && code <= OpCodes.Ldc_I4_8.Value) return code - OpCodes.Ldc_I4_0.Value;
        if (ins.Op == OpCodes.Ldc_I4_S || ins.Op == OpCodes.Ldc_I4) return ins.Operand;
        return null;
    }

    // CanonicalVars 게터가 만드는 동적 변수들의 (이름, 기본값)을 읽는다.
    private Dictionary<string, decimal> ReadVars(TypeDefinition type)
    {
        var vars = new Dictionary<string, decimal>();
        var constants = new Constants();
        foreach (var ins in Body(type, "get_CanonicalVars"))
        {
            if (Track(constants, ins) || ins.Op != OpCodes.Newobj) continue;

            var method = Method(ins.Operand);
            if (!method.Type.Contains("Var")) continue;
            // 이름 규칙: 명시한 문자열 > PowerVar<T>의 T 이름 > 타입 이름에서 "Var"를 뗀 것
            var name = constants.Text ?? method.GenericArg ?? method.Type.Split('`')[0].Replace("Var", "");
            if (constants.Number is decimal number) vars.TryAdd(name, number);
            constants.Clear();
        }
        return vars;
    }

    // OnUpgrade가 바꾸는 것을 "Damage+2, cost-1, +Retain" 꼴로 요약한다. 모르는 호출은 건너뛴다.
    private string ReadUpgrade(TypeDefinition type, Dictionary<int, string> keywords)
    {
        var changes = new List<string>();
        var constants = new Constants();
        string? variable = null; // 직전에 고른 동적 변수 이름
        foreach (var ins in Body(type, "OnUpgrade"))
        {
            if (Track(constants, ins) || (ins.Op != OpCodes.Call && ins.Op != OpCodes.Callvirt)) continue;

            var method = Method(ins.Operand);
            if (method.Type == "DynamicVarSet" && method.Name.StartsWith("get_"))
            {
                variable = method.Name == "get_Item" ? constants.Text : method.Name["get_".Length..];
                constants.Clear();
            }
            else if (method.Name is "UpgradeValueBy" or "UpgradeBy" && constants.Number is decimal delta)
            {
                var target = method.Name == "UpgradeBy" ? "cost" : variable ?? "value";
                changes.Add(target + delta.ToString("+0.##;-0.##", System.Globalization.CultureInfo.InvariantCulture));
                constants.Clear();
            }
            else if (method.Name is "AddKeyword" or "RemoveKeyword" && constants.Ints.Count > 0)
            {
                changes.Add((method.Name == "AddKeyword" ? "+" : "-") + keywords.GetValueOrDefault(constants.Ints[^1], "keyword"));
                constants.Clear();
            }
        }
        return string.Join(", ", changes);
    }

    // IL을 순서대로 읽으면서 스택에 올라온 상수(정수, decimal, 문자열)를 기억해 두는 곳.
    private sealed class Constants
    {
        public readonly List<int> Ints = [];
        public decimal? Decimal;
        public string? Text;

        // 가장 최근 숫자. decimal로 만들어진 값이 있으면 그것, 없으면 마지막 정수.
        public decimal? Number => Decimal ?? (Ints.Count > 0 ? Ints[^1] : null);

        public void Clear()
        {
            Ints.Clear();
            Decimal = null;
            Text = null;
        }
    }

    // 상수를 올리거나 decimal을 만드는 명령이면 기억하고 true를 돌려준다.
    private bool Track(Constants constants, Instruction ins)
    {
        if (IntConst(ins) is int value) { constants.Ints.Add(value); return true; }
        if (ins.Op == OpCodes.Ldstr) { constants.Text = UserString(ins.Operand); return true; }
        if (ins.Op == OpCodes.Ldsfld)
        {
            var (owner, field) = Field(ins.Operand);
            if (owner != "Decimal") return false;
            constants.Decimal = field switch { "One" => 1m, "Zero" => 0m, "MinusOne" => -1m, _ => constants.Decimal };
            return true;
        }
        if (ins.Op != OpCodes.Newobj && ins.Op != OpCodes.Call) return false;

        var method = Method(ins.Operand);
        if (method.Type != "Decimal") return false;
        var ints = constants.Ints;
        if (method.ParamCount == 1 && ints.Count > 0) constants.Decimal = ints[^1];
        else if (method.ParamCount == 5 && ints.Count >= 5)
            constants.Decimal = new decimal(ints[^5], ints[^4], ints[^3], ints[^2] != 0, (byte)ints[^1]);
        return true;
    }

    // 열거형의 값 → 이름. 네임스페이스가 바뀌어도 찾도록 이름만으로 고른다.
    private Dictionary<int, string> ReadEnum(string name)
    {
        var result = new Dictionary<int, string>();
        foreach (var type in _md.TypeDefinitions.Select(_md.GetTypeDefinition))
        {
            if (type.IsNested || _md.GetString(type.Name) != name) continue;
            foreach (var handle in type.GetFields())
            {
                var field = _md.GetFieldDefinition(handle);
                var constant = field.GetDefaultValue();
                if (constant.IsNil) continue;
                var c = _md.GetConstant(constant);
                var blob = _md.GetBlobReader(c.Value);
                result[Convert.ToInt32(blob.ReadConstant(c.TypeCode))] = _md.GetString(field.Name);
            }
            if (result.Count > 0) break;
        }
        return result;
    }

    private string UserString(int token) => _md.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FFFFFF));

    // 메서드 토큰이 가리키는 (선언 타입 이름, 첫 제네릭 인자 타입 이름, 메서드 이름, 파라미터 수)
    private (string Type, string? GenericArg, string Name, int ParamCount) Method(int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        switch (handle.Kind)
        {
            case HandleKind.MethodDefinition:
            {
                var method = _md.GetMethodDefinition((MethodDefinitionHandle)handle);
                var owner = _md.GetString(_md.GetTypeDefinition(method.GetDeclaringType()).Name);
                return (owner, null, _md.GetString(method.Name), ParamCount(method.Signature));
            }
            case HandleKind.MemberReference:
            {
                var member = _md.GetMemberReference((MemberReferenceHandle)handle);
                var (owner, arg) = TypeName(member.Parent);
                return (owner, arg, _md.GetString(member.Name), ParamCount(member.Signature));
            }
            case HandleKind.MethodSpecification:
            {
                var spec = _md.GetMethodSpecification((MethodSpecificationHandle)handle);
                var inner = Method(MetadataTokens.GetToken(spec.Method));
                var blob = _md.GetBlobReader(spec.Signature);
                blob.ReadByte();              // GENERICINST 표시
                blob.ReadCompressedInteger(); // 인자 수
                return (inner.Type, ReadTypeArg(ref blob), inner.Name, inner.ParamCount);
            }
            default:
                return ("", null, "", 0);
        }
    }

    private (string Type, string Name) Field(int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind != HandleKind.MemberReference) return ("", "");
        var member = _md.GetMemberReference((MemberReferenceHandle)handle);
        return (TypeName(member.Parent).Name, _md.GetString(member.Name));
    }

    private int ParamCount(BlobHandle signature)
    {
        var blob = _md.GetBlobReader(signature);
        if (blob.ReadSignatureHeader().IsGeneric) blob.ReadCompressedInteger();
        return blob.ReadCompressedInteger();
    }

    private (string Name, string? GenericArg) TypeName(EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                return (_md.GetString(_md.GetTypeDefinition((TypeDefinitionHandle)handle).Name), null);
            case HandleKind.TypeReference:
                return (_md.GetString(_md.GetTypeReference((TypeReferenceHandle)handle).Name), null);
            case HandleKind.TypeSpecification:
            {
                var blob = _md.GetBlobReader(_md.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                if (blob.ReadByte() != 0x15) return ("", null); // 제네릭 인스턴스(GENERICINST)만 다룬다
                blob.ReadByte();                                 // CLASS / VALUETYPE
                var definition = TypeName(blob.ReadTypeHandle()).Name;
                blob.ReadCompressedInteger();                    // 인자 수
                return (definition, ReadTypeArg(ref blob));
            }
            default:
                return ("", null);
        }
    }

    // 제네릭 인자가 클래스(0x12)나 값 타입(0x11)일 때만 이름을 돌려준다.
    private string? ReadTypeArg(ref BlobReader blob) =>
        blob.ReadByte() is 0x12 or 0x11 ? TypeName(blob.ReadTypeHandle()).Name : null;
}
