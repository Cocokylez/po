using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UsbCoder
{
    public enum Reaction { None, Liked, BuildsOn, MovedOn, Disliked }

    // "Does my friend like it?" Read from the user's next message, with no extra model call.
    public static class Feedback
    {
        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex PositiveWhole = new Regex(@"^(?:(?:ok(?:ay)?|oh|wow|yes|yep|yay|ayy?|ahh?|omg|bro|po)[\s,!.]*)*(?:thanks?|thank\s*(?:you|u)|ty(?:sm)?|thx|tnx|salamat|nice|great|perfect|awesome|amazing|cool|sweet|love\s+it|works|it\s+works(?:\s+now)?|it\s+worked|that\s+worked|works\s+now|working\s+now|gumana|ayos|galing|good\s+(?:job|one|answer|work)|well\s+done|exactly|correct|that'?s\s+(?:it|right|correct|perfect|great|nice)|yes|yep)(?:\s+(?:po|bro|man|dude|so\s+much|a\s+lot|very\s+much|again|na|talaga))*[\W_]*$", I);
        static readonly Regex PositiveLead = new Regex(@"^(?:(?:ok(?:ay)?|oh|wow|yes|yep)[\s,!.]*)?(?:thanks?|thank\s*(?:you|u)|ty|thx|salamat|nice|great|perfect|awesome|cool|it\s+works|it\s+worked|that\s+worked|works\s+now|working\s+now|gumana)(?:\s+(?:po|bro|man))?\s*[!.,;:]+", I);
        static readonly Regex PositiveAnywhere = new Regex(@"\b(?:thanks|thank\s+you|salamat|it\s+works\s+now|it\s+worked|that\s+worked|works\s+perfectly|works\s+great)\b", I);
        static readonly Regex NegativePhrase = new Regex(@"\b(?:doesn'?t\s+(?:work|compile|run)|does\s+not\s+(?:work|compile|run)|didn'?t\s+work|did\s+not\s+work|not\s+working|isn'?t\s+working|won'?t\s+(?:compile|run|work)|compile\s+error|compilation\s+error|cannot\s+find\s+symbol|exception\s+in\s+thread|still\s+(?:wrong|broken|not\s+working|has\s+(?:an?\s+)?errors?|getting|fails?|failing|the\s+same)|that'?s\s+(?:wrong|incorrect|not\s+(?:it|right|what\s+i))|not\s+what\s+i\s+(?:asked|wanted|meant)|wrong\s+(?:answer|output|code|result)|you\s+forgot|you\s+missed|hindi\s+gumana|ayaw\s+gumana|mali\s+(?:po|yung|ang))\b", I);
        static readonly Regex ProblemWord = new Regex(@"\b(?:error|errors|exception|bug|crash(?:es|ed)?|fails?|failed|wrong|broken|incorrect|missing)\b", I);
        static readonly Regex ComplaintStart = new Regex(@"^\W*(?:i\s+(?:got|get|have|am\s+getting)|i'?m\s+getting|got|getting|there'?s|theres|there\s+is|still|but)\b", I);
        static readonly Regex FollowUpStart = new Regex(@"^\W*(?:now|also|and\s+(?:now|also|add|make|then)|then|next|plus|add|change|make\s+(?:it|the|them|this)|fix|update|modify|rename|remove|replace|convert|turn\s+it|use\s+(?:a|an|the)|instead|it\b|its\b|it'?s\b|can\s+(?:you|u)\s+(?:also|now|add|make|change|fix|update|convert|explain\s+(?:it|this|that))|could\s+(?:you|u)\s+(?:also|add|make|change|fix)|what\s+about|how\s+about|why\s+(?:did|does|is)\s+(?:it|this|that|you)|explain\s+(?:it|this|that|the\s+code|line|how\s+(?:it|this))|but)\b", I);
        static readonly Regex RefersBack = new Regex(@"\b(?:this|that|above|previous|your\s+code|the\s+code|same|again|line\s+\d+|the\s+output|the\s+error)\b", I);

        public static bool IsFollowUp(string message)
        {
            string text = (message ?? "").Trim();
            if (text.Length == 0 || text.Length > 600) return false;
            return FollowUpStart.IsMatch(text) || (text.Length <= 140 && RefersBack.IsMatch(text));
        }
        public static bool IsNegative(string message)
        {
            string text = (message ?? "").Trim();
            if (text.Length == 0) return false;
            if (NegativePhrase.IsMatch(text)) return true;
            // "error on line 5" is a complaint; "what is a null pointer error?" is a new question.
            return ProblemWord.IsMatch(text) && (IsFollowUp(text) || ComplaintStart.IsMatch(text));
        }
        // Continues or complains about the last answer, rather than starting a new task.
        public static bool IsContinuation(string message) { return IsFollowUp(message) || IsNegative(message); }
        public static Reaction Classify(string message)
        {
            string text = (message ?? "").Trim();
            if (text.Length == 0) return Reaction.None;
            if (IsNegative(text)) return Reaction.Disliked;
            if (PositiveWhole.IsMatch(text) || PositiveLead.IsMatch(text) || (text.Length <= 160 && PositiveAnywhere.IsMatch(text))) return Reaction.Liked;
            return IsFollowUp(text) ? Reaction.BuildsOn : Reaction.MovedOn;
        }
    }

    // "Is this good?" Cheap checks that a code answer is complete and well formed.
    public static class AnswerQuality
    {
        static readonly Regex Fence = new Regex(@"(?m)^[ \t]*```");
        static readonly Regex Block = new Regex(@"(?m)^[ \t]*```[^\r\n]*\r?\n([\s\S]*?)^[ \t]*```");
        static readonly Regex Omission = new Regex(@"(?://|#)\s*(?:\.{3}|…|rest\s+of|remaining\s+(?:code|methods)|other\s+methods|same\s+as\s+(?:before|above)|existing\s+code|your\s+code\s+here|implementation\s+here|add\s+(?:your|the)\s+code)|^\s*(?:\.{3}|…)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        static readonly Regex Literals = new Regex(@"""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])'|//[^\n]*|/\*[\s\S]*?\*/");
        static readonly Regex Refusal = new Regex(@"^\W*(?:I'?m\s+sorry|sorry|I\s+can(?:not|'t)|as\s+an\s+ai)", RegexOptions.IgnoreCase);
        public static bool LooksGood(string answer)
        {
            if (string.IsNullOrWhiteSpace(answer) || answer.Length < 60 || answer.Length > 24000 || Refusal.IsMatch(answer)) return false;
            if (Fence.Matches(answer).Count % 2 != 0) return false;
            var blocks = Block.Matches(answer).Cast<Match>().Select(m => m.Groups[1].Value).Where(c => c.Trim().Length >= 20).ToList();
            if (blocks.Count == 0) return false;
            foreach (string code in blocks)
            {
                if (Omission.IsMatch(code)) return false;
                string body = Literals.Replace(code, "");
                if (body.Count(c => c == '{') != body.Count(c => c == '}') || body.Count(c => c == '(') != body.Count(c => c == ')') || body.Count(c => c == '[') != body.Count(c => c == ']')) return false;
            }
            return true;
        }
    }

    public sealed class GoodExample
    {
        public string Question { get; set; }
        public string Answer { get; set; }
        public int Score { get; set; }
        public int Uses { get; set; }
        public string CreatedUtc { get; set; }
        public string UpdatedUtc { get; set; }
    }

    // Answers the user liked, kept on the USB and reused as a guide for similar requests.
    public sealed partial class MindStore
    {
        const int MaxExamples = 120, ExampleChars = 1500;
        List<GoodExample> examples = new List<GoodExample>();
        string ExamplesFile { get { return Path.Combine(paths.Mind, "examples.json"); } }
        public IList<GoodExample> Examples { get { return examples.AsReadOnly(); } }
        void LoadExamples()
        {
            examples = (ReadJson(ExamplesFile, new List<GoodExample>()) ?? new List<GoodExample>())
                .Where(e => e != null && !string.IsNullOrWhiteSpace(e.Question) && !string.IsNullOrWhiteSpace(e.Answer)).ToList();
        }
        void SaveExamples() { StoreText(ExamplesFile, Json.Stringify(examples)); }
        static string NormalizeQuestion(string question)
        {
            string q = question ?? ""; int cut = q.IndexOf("\n\nUser-selected reference file:", StringComparison.Ordinal); if (cut >= 0) q = q.Substring(0, cut);
            q = Regex.Replace(q.Trim(), @"\s+", " "); return q.Length > 600 ? q.Substring(0, 600) : q;
        }
        GoodExample FindByQuestion(string question)
        { string q = NormalizeQuestion(question); return examples.FirstOrDefault(e => string.Equals(e.Question, q, StringComparison.OrdinalIgnoreCase)); }

        public bool LearnExample(string question, string answer, int score, bool trusted = false)
        {
            string q = NormalizeQuestion(question);
            if (q.Length < 8 || score <= 0 || answer == null) return false;
            if (trusted ? answer.Trim().Length < 20 : !AnswerQuality.LooksGood(answer)) return false;
            string now = DateTime.UtcNow.ToString("o"); var existing = FindByQuestion(q);
            if (existing == null) examples.Add(new GoodExample { Question = q, Answer = answer, Score = Math.Min(10, score), CreatedUtc = now, UpdatedUtc = now });
            else
            {
                // A short follow-up reply (only the changed method) must not replace a full program.
                if (trusted || answer.Length >= existing.Answer.Length * 0.6) existing.Answer = answer;
                existing.Score = Math.Min(10, existing.Score + score); existing.UpdatedUtc = now;
            }
            while (examples.Count > MaxExamples) examples.Remove(examples.OrderBy(e => e.Score).ThenBy(e => e.UpdatedUtc ?? "", StringComparer.Ordinal).First());
            SaveExamples(); return true;
        }
        public bool Demote(string question, int amount)
        {
            var existing = FindByQuestion(question); if (existing == null || amount <= 0) return false;
            existing.Score -= amount; if (existing.Score <= 0) examples.Remove(existing);
            SaveExamples(); return true;
        }
        public bool DemoteAnswer(string answer, int amount)
        { var existing = examples.FirstOrDefault(e => e.Answer == answer); return existing != null && Demote(existing.Question, amount); }
        int ForgetExamples(string phrase)
        {
            int dropped = examples.RemoveAll(e => e.Question.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0);
            if (dropped > 0) SaveExamples(); return dropped;
        }

        static readonly HashSet<string> Generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "java", "python", "code", "codes", "program", "programs", "class", "method", "methods", "function", "functions", "write", "make", "create", "build",
            "using", "use", "simple", "please", "can", "you", "the", "and", "for", "with", "that", "this", "how", "what", "give", "show", "example", "implement",
            "implementation", "only", "short", "complete", "full", "into", "from", "some", "need", "want", "help", "about", "also", "just", "like", "your", "our",
            "its", "are", "was", "has", "have", "will", "would", "could", "should", "does", "did", "not", "all", "any", "new", "one", "two", "then", "than", "them", "they", "there", "their" };
        static readonly Regex Explanation = new Regex(@"^\W*(?:what|why|when|who|whats|what's|explain|define|difference|is|are|does|do|can\s+you\s+explain)\b", RegexOptions.IgnoreCase);
        static readonly Regex WantsCode = new Regex(@"\b(?:write|create|make|build|implement|code|program|give\s+me|show\s+me)\b", RegexOptions.IgnoreCase);
        public GoodExample FindExample(string question)
        {
            string q = NormalizeQuestion(question);
            if (examples.Count == 0 || q.Length < 8 || q.Length > 3000 || Feedback.IsContinuation(q)) return null;
            if (Explanation.IsMatch(q) && !WantsCode.IsMatch(q)) return null;
            var query = Words(q); var specific = new HashSet<string>(query.Where(w => !Generic.Contains(w)));
            if (specific.Count == 0) return null;
            GoodExample best = null; double bestRank = 0;
            foreach (var e in examples)
            {
                var words = Words(e.Question); if (words.Count == 0) continue;
                int shared = words.Count(query.Contains), sharedSpecific = words.Count(specific.Contains);
                if (shared < 2 || sharedSpecific == 0) continue;
                double similarity = 0.5 * shared / Math.Min(words.Count, query.Count) + 0.5 * shared / Math.Sqrt((double)words.Count * query.Count);
                if (similarity < (e.Score >= 2 ? 0.4 : 0.55)) continue;
                double rank = similarity + 0.03 * Math.Min(e.Score, 10);
                if (rank > bestRank) { best = e; bestRank = rank; }
            }
            return best;
        }
        public void UsedExample(GoodExample example) { example.Uses++; }
        public string ExamplePrompt(GoodExample example)
        {
            return "Reference only: an earlier request similar to the current one, with an answer the user liked. Match its style, structure and level of detail, " +
                "but write a fresh, complete answer for the CURRENT request; do not copy features or names it did not ask for.\nEarlier request: " + example.Question +
                "\nAnswer the user liked:\n" + ClipExample(example.Answer, ExampleChars);
        }
        static string ClipExample(string answer, int size)
        {
            if (answer.Length <= size) return answer;
            int cut = answer.LastIndexOf('\n', size); if (cut < size / 2) cut = size;
            string part = answer.Substring(0, cut).TrimEnd();
            bool open = Regex.Matches(part, @"(?m)^[ \t]*```").Count % 2 == 1;
            return part + (open ? "\n```" : "") + "\n(Reference shortened here.)";
        }
        public string ExamplesOverview()
        {
            if (examples.Count == 0) return "Good answers learned: none yet. Po saves code answers you like (\"thanks\", \"it works\", or building on them).";
            return "Good answers learned (" + examples.Count + "):\n" + string.Join("\n", examples.OrderByDescending(e => e.Score).Take(8)
                .Select(e => "- " + (e.Question.Length > 90 ? e.Question.Substring(0, 90) + "..." : e.Question) + " (liked " + e.Score + ")"));
        }
    }
}
