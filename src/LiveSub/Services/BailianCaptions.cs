using System.Text.Json;

namespace LiveSub.Services;

internal sealed record BilingualCaption(string Id, string English, string Chinese, bool Final, bool Current);

// 每个会话独占配对表。翻译先到时暂存，直到服务端明确给出原文 ID。
internal sealed class BailianCaptions
{
    private sealed class TextPart { public string Text = ""; public bool Final; }
    private readonly Dictionary<string, TextPart> _sources = new(), _translations = new();
    private readonly Dictionary<string, string> _sourceOf = new(), _translationOf = new();
    private string? _current;

    private static string Field(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

    public BilingualCaption? Apply(JsonElement e)
    {
        var id = Field(e, "item_id");
        var type = Field(e, "type");
        string source;
        switch (type)
        {
            case "conversation.item.created":
                var item = e.GetProperty("item");
                id = Field(item, "id");
                if (Field(item, "role") == "user") { EnsureSource(id); break; }
                if (Field(item, "role") != "assistant") return null;
                source = Field(e, "previous_item_id");
                if (source.Length == 0) return null;
                _sourceOf[id] = source;
                _translationOf[source] = id;
                // 关联事件本身已确认原文编号，允许译文在英文草稿之前上屏。
                EnsureSource(source);
                id = source;
                break;
            case "conversation.item.input_audio_transcription.delta":
            case "conversation.item.input_audio_transcription.completed":
                Update(EnsureSource(id), e, type.EndsWith("completed"), "transcript");
                break;
            case "response.text.delta":
            case "response.text.done":
                if (!_translations.TryGetValue(id, out var translation)) _translations[id] = translation = new();
                Update(translation, e, type.EndsWith("done"), "text");
                if (!_sourceOf.TryGetValue(id, out var linked)) return null;
                id = linked;
                break;
            default: return null;
        }
        if (!_sources.TryGetValue(id, out var original)) return null;
        var target = _translationOf.TryGetValue(id, out var output) ? _translations.GetValueOrDefault(output) : null;
        return new(id, original.Text, target?.Text ?? "", original.Final && target?.Final == true, id == _current);
    }

    private TextPart EnsureSource(string id)
    {
        if (_sources.TryGetValue(id, out var source)) return source;
        _current = id;
        return _sources[id] = new();
    }

    private static void Update(TextPart part, JsonElement e, bool final, string field)
    {
        if (final) { part.Text = Field(e, field); part.Final = true; }
        else if (!part.Final) part.Text += Field(e, "delta");
    }
}
