using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsbCoder
{
    public sealed class UsbFileTools
    {
        public readonly string Root;
        readonly AppPaths app;
        readonly string backups;
        readonly bool requireRemovable;
        readonly string markerId;
        readonly Dictionary<string, string> readVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public UsbFileTools(string root, AppPaths app)
        {
            Root = Path.GetFullPath(root).TrimEnd('\\') + "\\"; this.app = app;
            backups = app == null ? Path.Combine(Root, ".po-backups") : Path.Combine(app.Mind, "file-backups");
            requireRemovable = app != null && new DriveInfo(Path.GetPathRoot(Root)).DriveType == DriveType.Removable;
            if (requireRemovable) markerId = File.ReadAllText(app.Marker).Trim();
        }
        public static UsbFileTools ForApp(AppPaths paths, bool preview)
        {
            if (preview) return null;
            try
            {
                string drive = Path.GetPathRoot(paths.Root);
                if (new DriveInfo(drive).DriveType != DriveType.Removable || !File.Exists(paths.Marker)) return null;
                return new UsbFileTools(drive, paths);
            }
            catch { return null; }
        }
        static bool Same(string a, string b) { return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        static bool Inside(string file, string folder) { return Same(file, folder) || file.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
        public string Resolve(string requested, bool writing)
        {
            if (requireRemovable)
            {
                var driveInfo = new DriveInfo(Path.GetPathRoot(Root)); AppPaths.AssertLocalDirectory(app.Root);
                if (!driveInfo.IsReady || driveInfo.DriveType != DriveType.Removable || !File.Exists(app.Marker) || File.ReadAllText(app.Marker).Trim() != markerId) throw new IOException("The registered USB is not connected. File access is paused.");
            }
            if (requested == null || requested.Length > 1024) throw new IOException("Choose a path inside the USB.");
            string text = requested.Replace('/', '\\'); if (text.Length == 0) text = ".";
            if (text.StartsWith("\\\\", StringComparison.Ordinal) || text.IndexOfAny(new[] {'\0','*','?','<','>','|','"'}) >= 0) throw new IOException("Network, device and wildcard paths are outside Po's file tools.");
            bool drive = Regex.IsMatch(text, @"^[A-Za-z]:\\");
            if (text.Contains(":" ) && (!drive || text.IndexOf(':', 2) >= 0)) throw new IOException("Drive-relative paths and alternate data streams are not allowed.");
            foreach (string part in text.Split('\\'))
                if (part != "." && part != ".." && (part.EndsWith(" ", StringComparison.Ordinal) || part.EndsWith(".", StringComparison.Ordinal) || Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase))) throw new IOException("This file name is not supported.");
            string full = Path.GetFullPath(drive ? text : Path.Combine(Root, text));
            if (!Inside(full, Root)) throw new IOException("Po can access only the USB. That path is outside it.");
            string current = full;
            while (!string.IsNullOrEmpty(current) && Inside(current, Root))
            {
                try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("Links, junctions and mounted folders are not followed."); }
                catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
                if (Same(current, Root)) break; current = Path.GetDirectoryName(current.TrimEnd('\\'));
            }
            if (writing && app != null)
            {
                var exact = new[] { app.Exe, app.Marker, app.Settings, Path.Combine(app.Mind, "personality.json"), Path.Combine(app.Mind, "memories.json") };
                var folders = new[] { Path.Combine(app.Root, "bin"), Path.Combine(app.Root, "models"), Path.Combine(app.Mind, "sessions"), backups };
                if (exact.Any(p => Same(full, p)) || folders.Any(p => Inside(full, p))) throw new IOException("Po protects its running program, model and memory records. Use memory commands to update remembered notes.");
            }
            return full;
        }
        public string Relative(string file) { string full = Resolve(file, false); return full.Length <= Root.Length ? "." : full.Substring(Root.Length); }
        static string Field(Dictionary<string, object> action, string name, string fallback)
        { object value; return action.TryGetValue(name, out value) && value is string ? (string)value : fallback; }
        public static bool AllowsWrites(string request)
        { return Regex.IsMatch(request, @"\b(create|write|save|edit|update|fix|build|generate|make|append|change|add|modify)\b", RegexOptions.IgnoreCase); }
        static string ReadText(string file)
        {
            using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Length > 1048576) throw new IOException("Text-file tools are limited to 1 MB per file.");
                using (var reader = new StreamReader(input, new UTF8Encoding(false, true), true))
                { string text = reader.ReadToEnd(); if (text.IndexOf('\0') >= 0) throw new IOException("Po edits text and source files, not binary files."); return text; }
            }
        }
        public string Execute(Dictionary<string, object> action, string request, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested(); string tool = Field(action, "tool", "");
            bool writing = tool == "write_file" || tool == "create_directory";
            if (writing && !AllowsWrites(request)) throw new IOException("This request does not ask for file changes.");
            string file = Resolve(Field(action, "path", "."), writing);
            if (tool == "list_files")
            {
                if (!Directory.Exists(file)) throw new IOException("That USB folder does not exist.");
                var found = new DirectoryInfo(file).EnumerateFileSystemInfos().Take(120).Select(i => new { path = i.FullName.Substring(Root.Length), type = (i.Attributes & FileAttributes.ReparsePoint) != 0 ? "link (not followed)" : i is DirectoryInfo ? "folder" : "file" }).ToArray();
                return Json.Stringify(new { ok = true, folder = Relative(file), entries = found, limit = 120 });
            }
            if (tool == "read_file")
            {
                string text = ReadText(file); readVersions[file] = Downloads.Hash(file); object raw; int offset = 0;
                if (action.TryGetValue("offset", out raw)) int.TryParse(Convert.ToString(raw), out offset);
                offset = Math.Max(0, Math.Min(offset, text.Length)); int count = Math.Min(2500, text.Length - offset);
                return Json.Stringify(new { ok = true, path = Relative(file), content = text.Substring(offset, count), nextOffset = offset + count < text.Length ? offset + count : -1, totalCharacters = text.Length });
            }
            if (tool == "create_directory")
            { Directory.CreateDirectory(file); return Json.Stringify(new { ok = true, created = Relative(file) }); }
            if (tool != "write_file") throw new IOException("That tool is unavailable. Po has USB text-file tools, not a command runner.");
            if (Same(file, Root) || Directory.Exists(file)) throw new IOException("Choose a file name inside the USB.");
            string content = Field(action, "content", null); if (content == null || Encoding.UTF8.GetByteCount(content) > 1048576) throw new IOException("Provide text content smaller than 1 MB.");
            string backup = null;
            if (File.Exists(file))
            {
                string readHash;
                if (!readVersions.TryGetValue(file, out readHash)) throw new IOException("Read the existing file before editing it.");
                if (!string.Equals(readHash, Downloads.Hash(file), StringComparison.OrdinalIgnoreCase)) throw new IOException("That file changed after it was read. Read it again before editing.");
                ReadText(file); Resolve(backups, false); Directory.CreateDirectory(backups);
                backup = Path.Combine(backups, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + "-" + Path.GetFileName(file));
                Resolve(backup, false); File.Copy(file, backup, false);
            }
            string parent = Path.GetDirectoryName(file); Resolve(parent, true); Directory.CreateDirectory(parent);
            string temp = Path.Combine(parent, ".po-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, content, new UTF8Encoding(false)); cancel.ThrowIfCancellationRequested(); Resolve(file, true);
                if (File.Exists(file))
                {
                    try { File.Replace(temp, file, null); }
                    catch (IOException) { File.Copy(temp, file, true); }
                    catch (PlatformNotSupportedException) { File.Copy(temp, file, true); }
                }
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) { Resolve(temp, false); File.Delete(temp); } }
            return Json.Stringify(new { ok = true, saved = Relative(file), characters = content.Length, backup = backup == null ? null : Relative(backup) });
        }
    }
}
