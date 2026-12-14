using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UsbCoder
{
    public static class ContextPlan
    {
        public const int ReplyTokens = 3072;
        public static int ByteUpperBound(List<Dictionary<string, string>> messages)
        {
            int count = 128;
            foreach (var message in messages) count += Encoding.UTF8.GetByteCount(message["content"]) + 64;
            return count;
        }
        public static int Required(int inputTokens)
        {
            int needed = inputTokens + ReplyTokens + 256;
            foreach (int size in new[] { 8192, 16384, 32768 }) if (needed <= size) return size;
            throw new ArgumentException("This prompt is larger than Po's 32K context with space for a full reply. Split the problem into parts or attach the relevant functions. Your input has been kept.");
        }
        // Use the model's own template and tokenizer for larger requests. Small
        // byte-bounded requests need no additional round trip. Old engines can
        // still use a conservative byte bound if these endpoints are absent.
        public static async Task<int> CountAsync(HttpClient client, List<Dictionary<string, string>> messages, CancellationToken cancel)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                timeout.CancelAfter(15000);
                try
                {
                    var template = await PostAsync(client, "apply-template", new { messages = messages }, timeout.Token);
                    object prompt;
                    if (!template.TryGetValue("prompt", out prompt) || !(prompt is string)) throw new InvalidOperationException("The model template response was invalid.");
                    var tokenized = await PostAsync(client, "tokenize", new { content = (string)prompt, add_special = true }, timeout.Token);
                    object raw; var tokens = tokenized.TryGetValue("tokens", out raw) ? raw as ArrayList : null;
                    if (tokens == null) throw new InvalidOperationException("The model tokenizer response was invalid.");
                    return tokens.Count;
                }
                catch (HttpRequestException) { cancel.ThrowIfCancellationRequested(); return ByteUpperBound(messages); }
                catch (OperationCanceledException) { cancel.ThrowIfCancellationRequested(); throw new TimeoutException("The model did not finish checking this large prompt. Your input has been kept; retry or split the problem into parts."); }
            }
        }
        static async Task<Dictionary<string, object>> PostAsync(HttpClient client, string endpoint, object body, CancellationToken cancel)
        {
            using (var content = new StringContent(Json.Stringify(body), Encoding.UTF8, "application/json"))
            using (var response = await client.PostAsync(endpoint, content, cancel))
            { response.EnsureSuccessStatusCode(); return Json.Object(await response.Content.ReadAsStringAsync()); }
        }
    }
}
