using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;

namespace SpireCoach.Core;

/// <summary>언어 모델 호출을 격리하는 경계. 검사에서는 가짜 구현으로 바꾼다.</summary>
public interface ILlm
{
    /// <summary>한 번 묻고 답 텍스트를 받는다.</summary>
    /// <param name="jsonSchema">null이면 자유 텍스트, 아니면 이 JSON 스키마를 따르는 JSON 문자열을 받는다.</param>
    /// <param name="webSearch">true면 모델이 웹 검색을 쓸 수 있다.</param>
    Task<string> AskAsync(string system, string user, string? jsonSchema, bool webSearch, CancellationToken ct);
}

/// <summary>Claude API 구현. 인증은 SDK 기본값(<c>ANTHROPIC_API_KEY</c> 또는 <c>ant auth login</c>)을 쓴다.</summary>
public sealed class ClaudeLlm : ILlm
{
    private const string Model = "claude-fable-5-2";
    private const int MaxOutputTokens = 64000; // 토큰. 사고 토큰 포함이라 넉넉히 둔다
    private const int MaxWebSearches = 8;      // 요청 한 번에 허용하는 검색 횟수
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(20); // 요청 하나가 이보다 길어지면 취소한다

    private readonly AnthropicClient _client = new();

    public async Task<string> AskAsync(string system, string user, string? jsonSchema, bool webSearch, CancellationToken ct)
    {
        JsonOutputFormat? format = jsonSchema is null
            ? null
            : new JsonOutputFormat { Schema = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(jsonSchema)! };
        List<ToolUnion>? tools = webSearch
            ? [new ToolUnion(new WebSearchTool20260209 { MaxUses = MaxWebSearches })]
            : null;

        var parameters = new MessageCreateParams
        {
            Model = Model,
            MaxTokens = MaxOutputTokens,
            System = system,
            Thinking = new ThinkingConfigAdaptive(),
            OutputConfig = new OutputConfig { Effort = Effort.High, Format = format },
            Tools = tools,
            Messages = [new UserMessageParam { Content = user }],
        };

        // 출력이 길어 HTTP 타임아웃을 피하려고 스트리밍으로 받는다. 재시도는 SDK 기본값(2회)에 맡긴다.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        var text = new StringBuilder();
        await foreach (var streamEvent in _client.Messages.CreateStreaming(parameters, cancellationToken: timeout.Token))
        {
            if (streamEvent.TryPickContentBlockDelta(out var block) && block.Delta.TryPickText(out var delta))
            {
                text.Append(delta.Text);
            }
            else if (streamEvent.TryPickDelta(out var message))
            {
                if (message.Delta.StopReason == "refusal")
                    throw new InvalidOperationException("Claude declined the request (stop_reason: refusal).");
                if (message.Delta.StopReason == "max_tokens")
                    throw new InvalidOperationException("Claude output was cut off (stop_reason: max_tokens).");
            }
        }
        return text.ToString();
    }
}
