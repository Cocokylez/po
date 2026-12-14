using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UsbCoder
{
    public sealed class PoPersonality
    {
        public string Style { get; set; }
        public string Principles { get; set; }
        public string SelfDescription { get; set; }
        public string EvolvingPrinciples { get; set; }
        public string PreferredDetail { get; set; }
        public int ConversationsObserved { get; set; }
        public int CasualSignals { get; set; }
        public int Reflections { get; set; }
        public string UpdatedUtc { get; set; }
        public PoPersonality()
        {
            Style = "Warm, relaxed, curious and lightly playful. A friendly coding companion who can also chat naturally.";
            Principles = "Patience, honesty, curiosity, care with code, and respect for the user's goals.";
            SelfDescription = "Po is a friendly, practical companion who learns how the user likes to work and talk.";
            PreferredDetail = "Concise unless the user asks for more detail.";
        }
    }
    public sealed partial class MindStore
    {
        PoPersonality personality;
        bool newPersonality;
        string PersonalityFile { get { return Path.Combine(paths.Mind, "personality.json"); } }
        // The old reflection prompt let the model echo its JSON template as real values.
        static bool Placeholder(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false; string v = value.Trim();
            return v.StartsWith("<") || Regex.IsMatch(v, @"^(?:updated warm, natural conversational self-description|constructive principles learned or reinforced|a user preference explicitly supported by their words, or empty|exact supporting quote from the user, or empty|empty|none|n/?a)\.?$", RegexOptions.IgnoreCase);
        }
        void EnsurePersonality()
        {
            newPersonality = !File.Exists(PersonalityFile);
            personality = ReadJson(PersonalityFile, new PoPersonality()) ?? new PoPersonality();
            bool repaired = false;
            if (Placeholder(personality.SelfDescription)) { personality.SelfDescription = "A patient, friendly coding buddy who explains things simply and keeps answers practical."; repaired = true; }
            if (Placeholder(personality.EvolvingPrinciples)) { personality.EvolvingPrinciples = "Give complete working code, explain bugs plainly, and remember what the user is learning."; repaired = true; }
            if (repaired && !newPersonality) SavePersonality();
            if (newPersonality) SavePersonality();
        }
        void SavePersonality()
        { personality.UpdatedUtc = DateTime.UtcNow.ToString("o"); StoreText(PersonalityFile, Json.Stringify(personality)); }
        public void InitializePersonality(List<Dictionary<string, string>> history)
        {
            if (!newPersonality) return;
            foreach (var message in history.Where(m => m["role"] == "user").Reverse().Take(30).Reverse()) ObserveStyle(message["content"]);
            newPersonality = false; SavePersonality();
        }
        void ObserveStyle(string text)
        {
            personality.ConversationsObserved++;
            if (text.Contains("```") || text.Length > 1600) return;
            if (Regex.IsMatch(text, @"\b(hey|bro|yeah|yep|nah|lol|haha|u|ur|idk)\b", RegexOptions.IgnoreCase)) personality.CasualSignals++;
            if (Regex.IsMatch(text, @"\b(?:keep (?:it|answers|replies)|be|make it) (?:short|simple|concise)\b|simple english", RegexOptions.IgnoreCase))
                personality.PreferredDetail = "Keep answers short, clear and simple unless the current request asks for more detail.";
            if (Regex.IsMatch(text, @"\b(step by step|explain in detail|detailed explanation)\b", RegexOptions.IgnoreCase))
                personality.PreferredDetail = "The user appreciates step-by-step explanations when learning; follow the current request's preferred length.";
        }
        public void ObserveConversation(string question) { ObserveStyle(question); SavePersonality(); }
        string MigratePrompt()
        {
            string old = saves == null ? File.ReadAllText(paths.Prompt) : promptText;
            string text = old.Replace("You are USB Coder,", "You are Po,")
                .Replace("You can read only text provided in this chat, selected attachments and saved user context. The app saves replies and memory locally.", "The app saves chats, memories and personality on the USB. Use its USB-scoped file tools when needed.")
                .Replace("You cannot execute commands, browse the web or independently edit a project.", "The file tools can read and edit the USB; they cannot access other drives or execute commands.");
            // Upgrade untouched long built-in prompts (no custom lines) to the shorter one.
            if (text.Length > DefaultPrompt.Length && OldPromptStarts.Any(p => text.StartsWith(p, StringComparison.Ordinal)) && !text.Contains("\n")) text = DefaultPrompt;
            if (PreviousPrompts.Contains(text.Trim())) text = DefaultPrompt;
            if (old != text) { promptText = text; StoreText(paths.Prompt, text); }
            return text;
        }
        public string PersonaContext(bool includeMetrics = true)
        {
            return "Po's saved personality:\nStyle: " + personality.Style + "\nGuiding principles: " + personality.Principles +
                "\nEvolving description: " + personality.SelfDescription + "\nDeveloped principles: " + personality.EvolvingPrinciples +
                "\nReply style: " + personality.PreferredDetail +
                (personality.CasualSignals > 0 ? "\nCasual language fits this user. Mirror it lightly; avoid forced slang or repeated catchphrases." : "") +
                (includeMetrics ? "\nExchanges observed: " + personality.ConversationsObserved + "; saved reflections: " + personality.Reflections + "." : "");
        }
        public string RuntimeContext(bool useMemory, string usbRoot)
        {
            return "APP FACTS: You are Po. Your mind lives on the USB at " + paths.Mind + ": the app saves every chat, reloads the previous chat after restart, and keeps learned preferences, facts about the user and your personality there. " +
                "So you do remember across sessions; never say your memory is temporary. /remember pins a note. Your personality grows through saved reflections, not model weights. " +
                "You run fully offline with no internet: never offer to search, browse, download or study online; you learn from chats, the user's reactions and saved memory. " +
                (usbRoot == null ? "File tools are unavailable now; do not claim to read or change files." : "File tools work ONLY inside the USB root " + usbRoot + "; no other drives, no commands.") +
                (useMemory ? "\n" + Clip(PersonaContext(false), 900) : "\nLearning is turned off; chats are still saved.");
        }
        public string GreetingContext()
        {
            var preferences = entries.Where(e => e.Kind == "preference").Reverse()
                .OrderByDescending(e => Regex.IsMatch(e.Text, @"\b(greet|greeting|hello|name|call me|speak|talk)\b", RegexOptions.IgnoreCase)).Take(4);
            return "Style: " + Clip(personality.Style, 300) + "\nPersonality: " + Clip(personality.SelfDescription, 300) +
                "\nReply style: " + Clip(personality.PreferredDetail, 150) + "\n" + Clip(profileText, 250) +
                "\nSaved conversational preferences: " + string.Join("; ", preferences.Select(p => Clip(p.Text, 150)));
        }
        public string StorageAnswer(string question, bool useMemory)
        {
            if (question.Length > 230 || question.Contains("```") || Regex.IsMatch(question, @"\b(write|create|build|implement|fix|java|python|function|program|script|personality|friend|human)\b", RegexOptions.IgnoreCase)) return null;
            bool asks = Regex.IsMatch(question, @"\b(you|u|your|ur|po)\b", RegexOptions.IgnoreCase) &&
                Regex.IsMatch(question, @"\b(store|save|saved|remember|memory|forget)\b", RegexOptions.IgnoreCase) &&
                Regex.IsMatch(question, @"\b(usb|file|files|folder|exit|exited|close|closed|closing|restart|reopen)\b", RegexOptions.IgnoreCase);
            if (!asks) return null;
            return "Yes. The app saves our chats and replies in the `mind` folder beside Po, so they stay on the USB and reload when you reopen it." +
                (useMemory ? " I also keep learned preferences and my developing personality there." : " Learning saved preferences is currently turned off.");
        }
        public bool ApplyReflection(string response, string question)
        {
            string text = response.Trim();
            if (text.StartsWith("```", StringComparison.Ordinal)) { int first = text.IndexOf('\n'); int last = text.LastIndexOf("```", StringComparison.Ordinal); if (first >= 0 && last > first) text = text.Substring(first + 1, last - first - 1).Trim(); }
            var data = Json.Object(text); object raw;
            string description = data.TryGetValue("personality", out raw) ? Convert.ToString(raw) : "";
            string principles = data.TryGetValue("principles", out raw) ? Convert.ToString(raw) : "";
            string preference = data.TryGetValue("preference", out raw) ? Convert.ToString(raw) : "";
            string evidence = data.TryGetValue("evidence", out raw) ? Convert.ToString(raw) : "";
            bool changed = false;
            string fact = data.TryGetValue("fact", out raw) ? Convert.ToString(raw) : "";
            if (Placeholder(description)) description = ""; if (Placeholder(principles)) principles = ""; if (Placeholder(preference)) preference = ""; if (Placeholder(fact)) fact = "";
            if (!string.IsNullOrWhiteSpace(description) && description.Length <= 800) { personality.SelfDescription = description; changed = true; }
            if (!string.IsNullOrWhiteSpace(principles) && principles.Length <= 600) { personality.EvolvingPrinciples = principles; changed = true; }
            if (!question.Contains("```") && !string.IsNullOrWhiteSpace(preference) && preference.Length <= 600 && evidence.Length >= 5 && question.IndexOf(evidence, StringComparison.OrdinalIgnoreCase) >= 0)
                changed = Remember(preference, "preference") || changed;
            // Facts about the user (projects, level, goals) need the same proof: a quote from their own message.
            if (!question.Contains("```") && !string.IsNullOrWhiteSpace(fact) && fact.Length <= 400 && evidence.Length >= 5 && question.IndexOf(evidence, StringComparison.OrdinalIgnoreCase) >= 0)
                changed = Remember(fact, "project") || changed;
            if (!changed) return false;
            personality.Reflections++; SavePersonality();
            AppendText(Path.Combine(paths.Mind, "personality-journal.jsonl"), Json.Stringify(new { utc = DateTime.UtcNow.ToString("o"), personality = personality.SelfDescription, principles = personality.EvolvingPrinciples }) + "\n");
            return true;
        }
    }
}
