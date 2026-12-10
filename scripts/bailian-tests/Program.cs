using System.Text.Json;
using LiveSub.Services;

// 直接回放服务端事件，文字相同的两句仍须独立归档。
var tracker = new BailianCaptions();
BilingualCaption? Apply(object e) => tracker.Apply(JsonSerializer.SerializeToElement(e));
void Expect(BilingualCaption? actual, BilingualCaption? expected)
{
    if (actual != expected) throw new Exception($"Expected {expected}, got {actual}");
}
const string delta = "conversation.item.input_audio_transcription.delta";
const string completed = "conversation.item.input_audio_transcription.completed";
Expect(Apply(new { type = delta, item_id = "a", delta = "Good" }), new("a", "Good", "", false, true));
Expect(Apply(new { type = "response.text.delta", item_id = "x", delta = "早" }), null);
Expect(Apply(new { type = "conversation.item.created", previous_item_id = "a", item = new { role = "assistant", id = "x" } }), new("a", "Good", "早", false, true));
Expect(Apply(new { type = delta, item_id = "b", delta = "Good" }), new("b", "Good", "", false, true));
Expect(Apply(new { type = "response.text.done", item_id = "x", text = "早上好" }), new("a", "Good", "早上好", false, false));
Expect(Apply(new { type = completed, item_id = "a", transcript = "Good morning!" }), new("a", "Good morning!", "早上好", true, false));
Expect(Apply(new { type = delta, item_id = "a", delta = "stale" }), new("a", "Good morning!", "早上好", true, false));
tracker = new BailianCaptions();
Expect(Apply(new { type = "response.text.done", item_id = "x", text = "旧句" }), null);
Expect(Apply(new { type = delta, item_id = "a", delta = "Restart" }), new("a", "Restart", "", false, true));
Console.WriteLine("PASS: 双语增量、交错、迟到关联、终稿修订、重启隔离");
tracker = new BailianCaptions();
Expect(Apply(new { type = "response.text.delta", item_id = "t", delta = "我" }), null);
Expect(Apply(new { type = "conversation.item.created", previous_item_id = "s", item = new { role = "assistant", id = "t" } }), new("s", "", "我", false, true));
Expect(Apply(new { type = "response.text.delta", item_id = "t", delta = "们" }), new("s", "", "我们", false, true));
Expect(Apply(new { type = completed, item_id = "s", transcript = "We" }), new("s", "We", "我们", false, true));
Expect(Apply(new { type = "response.text.done", item_id = "t", text = "我们。" }), new("s", "We", "我们。", true, true));
Console.WriteLine("PASS: 中文先到、连续增量、补入英文、双语定稿");
await SocketReplay.RunAsync();
