using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace AIHub
{
    internal static class CatalogStore
    {
        const int Limit = 512 * 1024;
        enum Operation { Add, Remove, Move, Update }
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static void Add(string path, Item item)
        {
            Validate(item);
            Edit(path, item, Operation.Add, null, null);
        }

        internal static void Update(string path, Item original, Item item)
        {
            if (original == null) throw new ArgumentNullException("original");
            Validate(item);
            Edit(path, item, Operation.Update, null, original);
        }

        internal static void Remove(string path, Item item)
        {
            if (item == null) throw new ArgumentNullException("item");
            // Even unavailable apps may be removed. Never resolve or open their targets.
            Edit(path, item, Operation.Remove, null, null);
        }

        internal static void Move(string path, Item item, Item destination)
        {
            if (item == null || destination == null) throw new InvalidOperationException("Select a destination.");
            Edit(path, item, Operation.Move, destination, null);
        }

        static void Validate(Item item)
        {
            if (item == null) throw new ArgumentNullException("item");
            CheckLabel(item.name, "name");
            CheckLabel(item.group, "group");
            if (item.kind != "exe" && item.kind != "appid" && item.kind != "cli" && item.kind != "url")
                throw new InvalidOperationException("Choose a supported app type.");
            CheckNote(item.note);
            string problem = Targets.Unavailable(item.kind, item.target, item.kind == "cli" ? item.cwd : null);
            if (problem != null) throw new InvalidOperationException(problem);
        }

        static void CheckLabel(string text, string field)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 80 || text != text.Trim() || text.Any(Char.IsControl))
                throw new InvalidOperationException("Enter a " + field + " of 1 to 80 characters with no surrounding spaces.");
        }

        static void CheckNote(string text)
        {
            if (text == null) return;
            if (text.Length > 160 || text != text.Trim() || text.Any(Char.IsControl))
                throw new InvalidOperationException("Enter a note of up to 160 characters with no surrounding spaces.");
        }

        static InvalidDataException InvalidCatalog()
        {
            return new InvalidDataException("Check apps.json. AI Hub needs a valid app list of at most 512 KB.");
        }

        static string Field(IDictionary<string, object> row, string key, bool optional = false)
        {
            object value;
            if (!row.TryGetValue(key, out value) || value == null)
            {
                if (optional) return null;
                throw InvalidCatalog();
            }
            string text = value as string;
            if (text == null || (!optional && String.IsNullOrWhiteSpace(text))) throw InvalidCatalog();
            return text;
        }

        static bool IsEnabled(IDictionary<string, object> row)
        {
            object flag;
            if (!row.TryGetValue("enabled", out flag) || flag == null) return true;
            if (!(flag is bool)) throw InvalidCatalog();
            return (bool)flag;
        }

        static bool SameTarget(Item item, string kind, string target)
        {
            if (!String.Equals(item.kind, kind, StringComparison.OrdinalIgnoreCase)) return false;
            if (item.kind != "url") return String.Equals(item.target, target, StringComparison.OrdinalIgnoreCase);
            // Uri normalizes the host and default port. Keep path, query and fragment case-sensitive.
            Uri other;
            return Uri.TryCreate(target, UriKind.Absolute, out other) &&
                   String.Equals(new Uri(item.target).AbsoluteUri, other.AbsoluteUri, StringComparison.Ordinal);
        }

        static bool SameEntry(IDictionary<string, object> row, Item item)
        {
            object name, kind, target, group;
            row.TryGetValue("name", out name);
            row.TryGetValue("kind", out kind);
            row.TryGetValue("target", out target);
            row.TryGetValue("group", out group);
            return String.Equals(name as string, item.name, StringComparison.Ordinal) &&
                   String.Equals(kind as string, item.kind, StringComparison.OrdinalIgnoreCase) &&
                   String.Equals(target as string, item.target, StringComparison.Ordinal) &&
                   String.Equals(group as string, item.group, StringComparison.Ordinal);
        }

        static IDictionary<string, object> NewRow(Item item)
        {
            var row = new Dictionary<string, object> {
                {"name", item.name}, {"note", item.note ?? ""}, {"kind", item.kind},
                {"target", item.target}, {"group", item.group}, {"enabled", true}
            };
            if (item.kind == "cli" && !String.IsNullOrWhiteSpace(item.cwd)) row["cwd"] = item.cwd;
            return row;
        }

        static void ApplyFields(IDictionary<string, object> row, Item item)
        {
            row["name"] = item.name;
            row["note"] = item.note ?? "";
            row["kind"] = item.kind;
            row["target"] = item.target;
            row["group"] = item.group;
            row["enabled"] = true;
            if (item.kind == "cli" && !String.IsNullOrWhiteSpace(item.cwd)) row["cwd"] = item.cwd;
            else row.Remove("cwd");
        }

        static void Edit(string path, Item item, Operation operation, Item destination, Item original)
        {
            if (operation == Operation.Update && original == null) throw new InvalidOperationException("Missing original tile.");
            path = Path.GetFullPath(path);
            string backup = path + ".bak";
            // Coordinate independent windows without leaving a lock file after a crash.
            using (var guard = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.Write,
                                               FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                var file = new FileInfo(path);
                if (file.Length > Limit || (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    (File.Exists(backup) && (File.GetAttributes(backup) & FileAttributes.ReparsePoint) != 0))
                    throw InvalidCatalog();
                byte[] originalBytes = File.ReadAllBytes(path);
                if (originalBytes.Length > Limit) throw InvalidCatalog();
                var json = new JavaScriptSerializer { MaxJsonLength = Limit };
                // Edit only the collection. Deserializing into Catalog would discard custom fields.
                var root = json.DeserializeObject(Utf8.GetString(originalBytes).TrimStart('\uFEFF')) as IDictionary<string, object>;
                object data;
                if (root == null || !root.TryGetValue("items", out data) || !(data is IList)) throw InvalidCatalog();
                var rows = ((IList)data).Cast<object>().ToList();
                int index = -1, newIndex = -1, revive = -1;
                var existing = new List<IDictionary<string, object>>();
                var enabled = new List<bool>();
                Item identity = operation == Operation.Update ? original : item;
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i] as IDictionary<string, object>;
                    if (row == null) throw InvalidCatalog();
                    string kind = Field(row, "kind"), target = Field(row, "target");
                    Field(row, "name"); Field(row, "group", true); Field(row, "note", true);
                    bool on = IsEnabled(row);
                    existing.Add(row); enabled.Add(on);

                    if ((operation == Operation.Remove || operation == Operation.Move || operation == Operation.Update) &&
                        SameEntry(row, identity))
                    {
                        if (index != -1) throw new InvalidOperationException("Multiple identical entries found. Review apps.json first.");
                        index = i;
                    }
                    if (operation == Operation.Add && SameTarget(item, kind, target))
                    {
                        if (on) throw new InvalidOperationException("This target is already in the app list.");
                        if (revive != -1) throw new InvalidOperationException("Multiple disabled entries match. Review apps.json first.");
                        revive = i;
                    }
                    if (operation == Operation.Move && SameEntry(row, destination))
                    {
                        if (newIndex != -1) throw new InvalidOperationException("Duplicate destination.");
                        newIndex = i;
                    }
                }

                if (operation == Operation.Add || operation == Operation.Update)
                {
                    int candidate = operation == Operation.Add ? revive : index;
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (i == candidate || !enabled[i]) continue;
                        string kind = Field(existing[i], "kind"), target = Field(existing[i], "target");
                        if (SameTarget(item, kind, target))
                            throw new InvalidOperationException("This target is already in the app list.");
                    }
                }

                if (operation == Operation.Add)
                {
                    if (revive >= 0) ApplyFields(existing[revive], item);
                    else
                    {
                        if (rows.Count >= 150) throw new InvalidOperationException("The app list is limited to 150 entries.");
                        rows.Add(NewRow(item));
                    }
                }
                else if (operation == Operation.Update)
                {
                    if (index < 0) throw new InvalidOperationException("The entry changed. Refresh the app list and try again.");
                    ApplyFields(existing[index], item);
                }
                else
                {
                    if (index < 0) throw new InvalidOperationException("The entry changed. Refresh the app list and try again.");
                    var moved = rows[index];
                    rows.RemoveAt(index);
                    if (operation == Operation.Move)
                    {
                        if (newIndex < 0) throw new InvalidOperationException("The list changed. Reopen AI Hub.");
                        rows.Insert(newIndex, moved);
                    }
                }
                root["items"] = rows;
                byte[] updated = Utf8.GetBytes(json.Serialize(root) + Environment.NewLine);
                if (updated.Length > Limit) throw InvalidCatalog();
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                bool created = false;
                try
                {
                    using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        stream.Write(updated, 0, updated.Length);
                        stream.Flush(true);
                    }
                    if (!File.ReadAllBytes(path).SequenceEqual(originalBytes))
                        throw new IOException("Another program changed the app list. Refresh it and try again.");
                    File.Replace(temp, path, backup);
                    created = false;
                }
                finally
                {
                    if (created) File.Delete(temp);
                }
            }
        }
    }
}
