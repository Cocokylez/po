using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UsbCoder
{
    public static class StreamApi
    {
        public static async Task<string> AskAsync(Uri baseUri, string authorization, List<Dictionary<string, string>> messages, Action<string> chunk, CancellationToken cancel, int maxTokens = 3072, int firstTokenTimeoutMs = 120000, int idleTimeoutMs = 45000, Func<bool> progressing = null, Action<string> status = null)
        {
            var request = (HttpWebRequest)WebRequest.Create(new Uri(baseUri, "v1/chat/completions"));
            request.Method = "POST"; request.Proxy = null; request.KeepAlive = false;
            request.ContentType = "application/json"; request.Accept = "text/event-stream";
            request.Timeout = 1200000; request.ReadWriteTimeout = 1200000;
            request.AllowWriteStreamBuffering = false; request.ServicePoint.Expect100Continue = false;
            if (!string.IsNullOrEmpty(authorization)) request.Headers[HttpRequestHeader.Authorization] = authorization;
            byte[] body = Encoding.UTF8.GetBytes(Json.Stringify(new { model = "LLaMA_CPP", messages = messages, temperature = 0.2, max_tokens = maxTokens, stream = true, cache_prompt = true }));
            request.ContentLength = body.Length;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using (deadline.Token.Register(delegate { request.Abort(); }))
            using (var monitor = new InferenceDeadline(deadline, firstTokenTimeoutMs, idleTimeoutMs, progressing, status))
            {
                try
                {
                    using (var output = await request.GetRequestStreamAsync()) await output.WriteAsync(body, 0, body.Length, deadline.Token);
                    using (var response = (HttpWebResponse)await request.GetResponseAsync())
                    using (var input = response.GetResponseStream())
                    using (var reader = new StreamReader(input, Encoding.UTF8))
                        return await ReadAsync(reader, delegate(string part) { monitor.TextReceived(); if (chunk != null) chunk(part); }, deadline.Token);
                }
                catch (WebException ex)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (deadline.IsCancellationRequested) throw new TimeoutException(monitor.Message, ex);
                    if (ex.Response != null)
                    {
                        using (var response = (HttpWebResponse)ex.Response)
                        using (var reader = new StreamReader(response.GetResponseStream()))
                        {
                            throw new ModelHttpException((int)response.StatusCode, "The model could not answer (HTTP " + (int)response.StatusCode + "). See mind/logs/engine.log for the server details.", ex);
                        }
                    }
                    throw;
                }
                catch (Exception ex) { cancel.ThrowIfCancellationRequested(); if (deadline.IsCancellationRequested) throw new TimeoutException(monitor.Message, ex); throw; }
            }
        }
        public static async Task<string> ReadAsync(TextReader reader, Action<string> chunk, CancellationToken cancel)
        {
            var answer = new StringBuilder(); bool limited = false; bool complete = false;
            string line;
            while ((line = await LineAsync(reader, cancel)) != null)
            {
                cancel.ThrowIfCancellationRequested();
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                string payload = line.Substring(5).Trim();
                if (payload == "[DONE]") { complete = true; break; }
                if (payload.Length == 0) continue;
                var data = Json.Object(payload); object raw;
                if (data.TryGetValue("error", out raw)) throw new InvalidOperationException("The model reported an error: " + Json.Stringify(raw));
                if (!data.TryGetValue("choices", out raw)) continue;
                var choices = raw as ArrayList;
                if (choices == null || choices.Count == 0) continue;
                var choice = (Dictionary<string, object>)choices[0]; object deltaValue;
                if (choice.TryGetValue("delta", out deltaValue))
                {
                    var delta = deltaValue as Dictionary<string, object>; object content;
                    if (delta != null && delta.TryGetValue("content", out content) && content is string)
                    { string part = (string)content; answer.Append(part); if (chunk != null && part.Length > 0) chunk(part); }
                }
                object reason;
                if (choice.TryGetValue("finish_reason", out reason) && reason != null && Convert.ToString(reason).Length > 0)
                { limited = Convert.ToString(reason) == "length"; complete = true; break; }
            }
            cancel.ThrowIfCancellationRequested();
            if (!complete) throw new IOException("The model connection ended before the reply finished. The partial reply remains visible; it was not saved as a completed answer.");
            if (answer.Length == 0) throw new InvalidOperationException("The model returned an empty answer. Try asking again.");
            if (limited)
            {
                const string note = "\n\n[Reply limit reached. Send 'continue from where you stopped' for the remaining code.]";
                answer.Append(note); if (chunk != null) chunk(note);
            }
            return answer.ToString();
        }
        static async Task<string> LineAsync(TextReader reader, CancellationToken cancel)
        {
            var pending = reader.ReadLineAsync(); var cancelled = new TaskCompletionSource<bool>();
            using (cancel.Register(delegate { cancelled.TrySetResult(true); }))
            {
                if (await Task.WhenAny(pending, cancelled.Task) != pending)
                { Observe(pending); cancel.ThrowIfCancellationRequested(); }
                cancel.ThrowIfCancellationRequested(); return await pending;
            }
        }
        static void Observe(Task task) { task.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted); }
    }
}
