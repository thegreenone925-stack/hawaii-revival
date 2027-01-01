using System.Net;
using System.Text.Json;

namespace Rbx.Api.Tests;

[Collection("db")]
public class ChatTests(TestApp app) : CommerceBase(app)
{
    const string C = "/_h/apis/platform-chat-api/v1";

    async Task<(Client A, long AId, Client B, long BId)> Friends(string a, string b)
    {
        var ca = App.NewClient(); var ia = await ca.SignUp(a);
        var cb = App.NewClient(); var ib = await cb.SignUp(b);
        await ca.Post($"/v1/users/{ib}/request-friendship");
        await cb.Post($"/v1/users/{ia}/accept-friend-request");
        return (ca, ia, cb, ib);
    }

    static async Task<string> NewChat(Client c, long other)
    {
        var r = await c.Post(C + "/create-conversations", new { conversations = new[] { new { type = "one_to_one", participant_user_ids = new[] { other } } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Client.Json(r)).GetProperty("conversations")[0].GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task One_to_one_is_unique_per_pair_and_friends_only()
    {
        var (a, _, b, bId) = await Friends("ChatA1", "ChatB1");
        var id1 = await NewChat(a, bId);
        Assert.Equal(id1, await NewChat(a, bId));
        var stranger = await App.NewClient().SignUp("ChatS1");
        var r = await a.Post(C + "/create-conversations", new { conversations = new[] { new { type = "one_to_one", participant_user_ids = new[] { stranger } } } });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Messages_round_trip_with_unread_counts_and_read_marking()
    {
        var (a, aId, b, bId) = await Friends("ChatA2", "ChatB2");
        var id = await NewChat(a, bId);
        var sent = await Client.Json(await a.Post(C + "/send-messages", new { conversation_id = id, messages = new[] { new { content = "hello there" } } }));
        Assert.Equal("success", sent.GetProperty("messages")[0].GetProperty("status").GetString());

        Assert.Equal(1, (await Client.Json(await b.Get(C + "/get-conversation-metadata"))).GetProperty("global_unread_message_count").GetInt32());
        var list = await Client.Json(await b.Get(C + "/get-user-conversations?pageSize=20"));
        var conv = list.GetProperty("conversations")[0];
        Assert.Equal("channels", conv.GetProperty("source").GetString());
        Assert.Equal(1, conv.GetProperty("unread_message_count").GetInt32());
        Assert.True(conv.GetProperty("user_data").TryGetProperty(aId.ToString(), out _));

        var msgs = await Client.Json(await b.Get($"{C}/get-conversation-messages?conversation_id={id}"));
        var m = msgs.GetProperty("messages")[0];
        Assert.Equal("hello there", m.GetProperty("content").GetString());
        Assert.Equal(aId, m.GetProperty("sender_user_id").GetInt64());
        Assert.False(m.GetProperty("read").GetBoolean());

        await b.Post(C + "/mark-conversations", new { conversation_ids = new[] { id } });
        Assert.Equal(0, (await Client.Json(await b.Get(C + "/get-conversation-metadata"))).GetProperty("global_unread_message_count").GetInt32());
    }

    [Fact]
    public async Task Blocked_terms_are_moderated_and_not_stored()
    {
        var (a, _, b, bId) = await Friends("ChatA3", "ChatB3");
        var id = await NewChat(a, bId);
        var r = await Client.Json(await a.Post(C + "/send-messages", new { conversation_id = id, messages = new[] { new { content = "this has ExampleBlockedTerm inside" } } }));
        Assert.Equal("moderated", r.GetProperty("messages")[0].GetProperty("status").GetString());
        var msgs = await Client.Json(await b.Get($"{C}/get-conversation-messages?conversation_id={id}"));
        Assert.Equal(0, msgs.GetProperty("messages").GetArrayLength());
    }

    [Fact]
    public async Task Outsiders_cannot_read_or_post_and_unfriending_stops_one_to_one_chat()
    {
        var (a, aId, b, bId) = await Friends("ChatA4", "ChatB4");
        var id = await NewChat(a, bId);
        var outsider = App.NewClient(); await outsider.SignUp("ChatO4");
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Get($"{C}/get-conversation-messages?conversation_id={id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Post(C + "/send-messages", new { conversation_id = id, messages = new[] { new { content = "hi" } } })).StatusCode);

        await a.Post($"/v1/users/{bId}/unfriend");
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Post(C + "/send-messages", new { conversation_id = id, messages = new[] { new { content = "still there?" } } })).StatusCode);
    }

    [Fact]
    public async Task Too_long_messages_are_rejected()
    {
        var (a, _, _, bId) = await Friends("ChatA5", "ChatB5");
        var id = await NewChat(a, bId);
        var r = await a.Post(C + "/send-messages", new { conversation_id = id, messages = new[] { new { content = new string('x', 501) } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("TextTooLong", (await Client.Json(r)).GetProperty("errors")[0].GetProperty("message").GetString());
    }
}
