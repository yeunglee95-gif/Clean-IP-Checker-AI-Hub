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
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static void Add(string path, Item item)
        {
            if (item == null) throw new ArgumentNullException("item");
            CheckLabel(item.name, "name");
            CheckLabel(item.group, "group");
            if (item.kind != "exe" && item.kind != "appid" && item.kind != "cli" && item.kind != "url")
                throw new InvalidOperationException("Choose a supported app type.");
            string problem = Targets.Unavailable(item.kind, item.target);
            if (problem != null) throw new InvalidOperationException(problem);
            Edit(path, item, true);
        }

        internal static void Remove(string path, Item item)
        {
            if (item == null) throw new ArgumentNullException("item");
            // Even unavailable apps may be removed. Never resolve or open their targets.
            Edit(path, item, false);
        }

        static void CheckLabel(string text, string field)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 80 || text != text.Trim() || text.Any(Char.IsControl))
                throw new InvalidOperationException("Enter a " + field + " of 1 to 80 characters with no surrounding spaces.");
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

        static bool SameTarget(Item item, string kind, string target)
        {
            if (!String.Equals(item.kind, kind, StringComparison.OrdinalIgnoreCase)) return false;
            if (item.kind != "url") return String.Equals(item.target, target, StringComparison.OrdinalIgnoreCase);
            // Uri normalizes the host and default port. Keep path, query and fragment case-sensitive.
            Uri other;
            return Uri.TryCreate(target, UriKind.Absolute, out other) &&
                   String.Equals(new Uri(item.target).AbsoluteUri, other.AbsoluteUri, StringComparison.Ordinal);
        }

        internal static void Move(string path,Item item,Item destination){
            if(item==null||destination==null)throw new InvalidOperationException("Select a destination.");
            Edit(path,item,false,destination);
        }

        static void Edit(string path, Item item, bool adding,Item destination=null)
        {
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
                byte[] original = File.ReadAllBytes(path);
                if (original.Length > Limit) throw InvalidCatalog();
                var json = new JavaScriptSerializer { MaxJsonLength = Limit };
                // Edit only the collection. Deserializing into Catalog would discard custom fields.
                var root = json.DeserializeObject(Utf8.GetString(original).TrimStart('\uFEFF')) as IDictionary<string, object>;
                object data;
                if (root == null || !root.TryGetValue("items", out data) || !(data is IList)) throw InvalidCatalog();
                var rows = ((IList)data).Cast<object>().ToList();
                int index = -1, newIndex = -1;
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i] as IDictionary<string, object>;
                    object flag;
                    if (row == null || (row.TryGetValue("enabled", out flag) && flag != null && !(flag is bool)))
                        throw InvalidCatalog();
                    string kind = Field(row, "kind"), target = Field(row, "target");
                    string name = Field(row, "name"), group = Field(row, "group", true);
                    Field(row, "note", true);
                    if (adding && SameTarget(item, kind, target))
                        throw new InvalidOperationException("This target is already in the app list.");
                    if (destination!=null && name==destination.name && kind==destination.kind && target==destination.target && group==destination.group){
                        if(newIndex!=-1)throw new InvalidOperationException("Duplicate destination.");
                        newIndex=i;
                    }
                    if (!adding && name == item.name && kind == item.kind && target == item.target && group == item.group)
                    {
                        if (index != -1) throw new InvalidOperationException("Multiple identical entries found. Review apps.json first.");
                        index = i;
                    }
                }
                if (adding)
                {
                    if (rows.Count >= 150) throw new InvalidOperationException("The app list is limited to 150 entries.");
                    rows.Add(item);
                }
                else
                {
                    if (index < 0) throw new InvalidOperationException("The entry changed. Refresh the app list and try again.");
                    var moved=rows[index];
                    rows.RemoveAt(index);
                    if(destination!=null){
                        if(newIndex<0)throw new InvalidOperationException("The list changed. Reopen AI Hub.");
                        rows.Insert(newIndex,moved);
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
                    if (!File.ReadAllBytes(path).SequenceEqual(original))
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

