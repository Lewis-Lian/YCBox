using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace YCBox.Core.Moving
{
    /// <summary>一次搬家的记录：从哪搬到哪、怎么搬的、备份在哪。</summary>
    [DataContract]
    public sealed class MoveRecord
    {
        [DataMember] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        /// <summary>原来的位置（链接所在 / 个人文件夹原路径）。</summary>
        [DataMember] public string Source { get; set; }
        /// <summary>搬过去的真实位置。</summary>
        [DataMember] public string Target { get; set; }
        /// <summary>搬家时选的目标文件夹，例如 D:\YCBoxMoving。</summary>
        [DataMember] public string Root { get; set; }
        /// <summary>原位置留下的备份；已删除时为 null。</summary>
        [DataMember] public string Backup { get; set; }
        /// <summary>个人文件夹的 ID；目录联接方式为 null。</summary>
        [DataMember] public string KnownFolderId { get; set; }
        [DataMember] public MoveKind Kind { get; set; }
        [DataMember] public long Bytes { get; set; }
        [DataMember] public long Files { get; set; }
        [DataMember] public DateTime MovedAt { get; set; }

        public bool IsKnownFolder => !string.IsNullOrEmpty(KnownFolderId);
        public Guid KnownId => IsKnownFolder ? new Guid(KnownFolderId) : Guid.Empty;

        /// <summary>显示用的名字：个人文件夹用中文名，其他用文件夹名。</summary>
        public string Name
        {
            get
            {
                if (IsKnownFolder)
                {
                    var known = KnownFolders.ById(KnownId);
                    if (known != null)
                        return known.Name;
                }
                return Path.GetFileName(Source?.TrimEnd('\\'));
            }
        }

        public bool HasBackup => !string.IsNullOrEmpty(Backup) && Directory.Exists(Backup);
    }

    /// <summary>搬家记录存在 %LocalAppData%\YCBox\moves.json。</summary>
    public sealed class MoveStore
    {
        public MoveStore(string path = null)
        {
            Path = path ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", "moves.json");
        }

        public string Path { get; }

        private static DataContractJsonSerializer Serializer() =>
            new DataContractJsonSerializer(typeof(List<MoveRecord>), new DataContractJsonSerializerSettings { DateTimeFormat = new DateTimeFormat("yyyy-MM-ddTHH:mm:ss") });

        public List<MoveRecord> Load()
        {
            try
            {
                if (!File.Exists(Path))
                    return new List<MoveRecord>();
                using (var stream = File.OpenRead(Path))
                    return (List<MoveRecord>)Serializer().ReadObject(stream) ?? new List<MoveRecord>();
            }
            catch (Exception)
            {
                // 记录坏了时保留一份，免得被覆盖掉
                try
                {
                    File.Copy(Path, Path + ".bad", true);
                }
                catch (Exception)
                {
                    // 忽略
                }
                return new List<MoveRecord>();
            }
        }

        public void Save(IEnumerable<MoveRecord> records)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            var temp = Path + ".tmp";
            using (var stream = File.Create(temp))
                Serializer().WriteObject(stream, new List<MoveRecord>(records));
            if (File.Exists(Path))
                File.Replace(temp, Path, null);
            else
                File.Move(temp, Path);
        }
    }

    /// <summary>软件设置，存在 %LocalAppData%\YCBox\settings.ini（键=值）。</summary>
    public sealed class AppSettings
    {
        public AppSettings(string path = null)
        {
            Path = path ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", "settings.ini");
        }

        public string Path { get; }

        /// <summary>搬家的目标文件夹；为空时用 <see cref="MoveRules.DefaultRoot"/>。</summary>
        public string MoveRoot { get; set; }

        /// <summary>搬完后立即删除原位置的备份。</summary>
        public bool DeleteBackupAfterMove { get; set; }

        public static AppSettings Load(string path = null)
        {
            var settings = new AppSettings(path);
            try
            {
                if (!File.Exists(settings.Path))
                    return settings;
                foreach (var line in File.ReadAllLines(settings.Path, Encoding.UTF8))
                {
                    var i = line.IndexOf('=');
                    if (i <= 0)
                        continue;
                    var key = line.Substring(0, i).Trim();
                    var value = line.Substring(i + 1).Trim();
                    if (key == "MoveRoot")
                        settings.MoveRoot = value.Length == 0 ? null : value;
                    else if (key == "DeleteBackupAfterMove")
                        settings.DeleteBackupAfterMove = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception)
            {
                // 读不到就用默认值
            }
            return settings;
        }

        public void Save()
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            File.WriteAllLines(Path, new[]
            {
                "MoveRoot=" + (MoveRoot ?? ""),
                "DeleteBackupAfterMove=" + (DeleteBackupAfterMove ? "1" : "0"),
            }, new UTF8Encoding(false));
        }

        /// <summary>实际要用的目标文件夹。</summary>
        public string EffectiveMoveRoot => string.IsNullOrWhiteSpace(MoveRoot) ? MoveRules.DefaultRoot() : MoveRoot.Trim();
    }
}
