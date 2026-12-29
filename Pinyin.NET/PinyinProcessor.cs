using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinyin.NET;

public class PinyinProcessor
{
    private const char FirstChinese = '\u4e00';
    private const char LastChinese = '\u9fa5';
    private const string Separators = " _-.,!@#$%^&*()+=[]{}\\|;:\"'<>?/~";
    private readonly string[]?[] _readings = new string[LastChinese - FirstChinese + 1][];

    public PinyinProcessor(PinyinFormat format = PinyinFormat.WithoutTone)
    {
        // A single table owns the readings. Only the original CJK range is tokenized.
        var syllables = new Dictionary<string, string>(StringComparer.Ordinal);
        LoadResource("Pinyin.NET.char_base_a.json");
        LoadResource("Pinyin.NET.char_common_base_a.json");

        void LoadResource(string resourceName)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream is null || JsonSerializer.Deserialize<CharModel[]>(stream) is not { } data) return;
            foreach (var item in data)
            {
                if (item.Char.Length != 1 || item.Char[0] is < FirstChinese or > LastChinese) continue;
                ref var slot = ref _readings[item.Char[0] - FirstChinese];
                if (slot is not null) continue; // Base dictionary takes precedence.
                var pinyins = item.Pinyin;
                var count = 0;
                foreach (var raw in pinyins)
                {
                    if (!syllables.TryGetValue(raw, out var reading))
                    {
                        reading = format == PinyinFormat.WithoutTone ? RemoveDiacritics(raw) : raw;
                        syllables.Add(raw, reading);
                    }
                    if (format != PinyinFormat.WithoutTone || Array.IndexOf(pinyins, reading, 0, count) < 0)
                        pinyins[count++] = reading;
                }
                if (count != pinyins.Length) Array.Resize(ref pinyins, count);
                slot = pinyins;
            }
        }
    }

    /// <summary>
    /// 获取适用于 PinyinSearcher 的 Token 数组结构
    /// </summary>
    /// <param name="text">原始文本</param>
    /// <returns>拼音Token数组</returns>
    public PinyinToken[] GetTokens(string text)
    {
        // 复用你现有的 GetPinyin 逻辑进行分词和查字典
        var pinyinItem = GetPinyin(text);

        if (pinyinItem.Keys is not { } keys || pinyinItem.SplitWords is not { } words || keys.Count != words.Length)
            throw new InvalidOperationException("Each token must have a corresponding source word.");

        var tokens = new PinyinToken[keys.Count];
        for (int i = 0; i < tokens.Length; i++)
        {
            var pinyinList = keys[i];
            var originalStr = words[i];

            // 转换 List<string> 为 string[]
            string[] fullPinyins = pinyinList.ToArray();

            // 提取首字母 (去重)
            // 如果是英文单词 "Code"，首字母为 'c'
            // 如果是中文 "行"，首字母为 ['x', 'h']
            char[] firstChars = fullPinyins
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(p => p[0])
                .Distinct()
                .ToArray();

            tokens[i] = new PinyinToken
            {
                Full = fullPinyins,
                First = firstChars,
                Original = originalStr
            };
        }

        return tokens;
    }

    public PinyinItem GetPinyin(string text, bool withZhongWen = false)
    {
        var result = new List<List<string>>();
        var split = new List<string>();
        var sb = new StringBuilder();

        for (var i = 0; i < text.Length; i++)
        {
            var cChar = text[i];
            if (cChar is >= FirstChinese and <= LastChinese)
            {
                var input = cChar.ToString();
                if (sb.Length > 0)
                {
                    result.Add([sb.ToString().ToLower()]);
                    split.Add(sb.ToString());
                    sb.Clear();
                }

                if (_readings[cChar - FirstChinese] is { } pinyins)
                {
                    var list = new List<string>(pinyins);
                    if (withZhongWen) list.Add(input);
                    result.Add(list);
                    split.Add(input);
                }
                else
                {
                    result.Add([input]);
                    split.Add(input);
                }
            }
            // 2. 非中文处理
            else
            {
                // 遇到大写字母，切断之前的 buffer (驼峰分词)
                if (cChar is >= 'A' and <= 'Z')
                {
                    if (sb.Length > 0)
                    {
                        result.Add([sb.ToString().ToLower()]);
                        split.Add(sb.ToString());
                        sb.Clear();
                    }

                    sb.Append(cChar);
                }
                else if (Separators.Contains(cChar))
                {
                    if (sb.Length > 0)
                    {
                        result.Add([sb.ToString().ToLower()]);
                        split.Add(sb.ToString());
                        sb.Clear();
                    }
                    var separator = cChar.ToString();
                    result.Add([separator]);
                    split.Add(separator);
                }
                else
                {
                    sb.Append(cChar);
                }
            }
        }

        // 处理剩余的 buffer
        if (sb.Length > 0)
        {
            result.Add([sb.ToString().ToLower()]);
            split.Add(sb.ToString());
        }

        return new PinyinItem()
        {
            SplitWords = split.ToArray(),
            Keys = result,
        };
    }

    private static string RemoveDiacritics(string text)
    {
        var normalizedString = text.Normalize(NormalizationForm.FormD);
        var stringBuilder = new StringBuilder();
        foreach (var c in normalizedString)
        {
            var unicodeCategory = CharUnicodeInfo.GetUnicodeCategory(c);
            if (unicodeCategory != UnicodeCategory.NonSpacingMark)
            {
                stringBuilder.Append(c);
            }
        }

        return stringBuilder.ToString();
    }

    // 定义 JSON 数据模型
    private sealed class CharModel(string @char, string[] pinyin)
    {
        [JsonPropertyName("char")]
        public string Char { get; } = @char ?? throw new JsonException("Missing char in pinyin data.");

        [JsonPropertyName("pinyin")]
        public string[] Pinyin { get; } = pinyin ?? throw new JsonException("Missing pinyin in pinyin data.");
    }
}