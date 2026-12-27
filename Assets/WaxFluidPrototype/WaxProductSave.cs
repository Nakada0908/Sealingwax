using System;
using System.IO;
using System.Threading;
using Newtonsoft.Json;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxProductSave
    {
        internal const string FileName = "wax-product-save.json";
        private const int CurrentVersion = 1;
        private readonly string path;
        internal long Generation { get; private set; }

        [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
        private sealed class SaveData
        {
            internal int Version;
            internal long Generation;
            internal WaxProductState State;
        }

        // 読み取り専用の色合計を、各成分の整数値のまま復元する。
        private sealed class ColourConverter : JsonConverter<WaxColorTotals>
        {
            [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
            private sealed class Channels
            {
                internal long R;
                internal long G;
                internal long B;
            }

            public override void WriteJson(JsonWriter writer, WaxColorTotals value, JsonSerializer serializer)
                => serializer.Serialize(writer, new Channels { R = value.R, G = value.G, B = value.B });

            public override WaxColorTotals ReadJson(JsonReader reader, Type objectType,
                WaxColorTotals existingValue, bool hasExistingValue, JsonSerializer serializer)
            {
                var channels = serializer.Deserialize<Channels>(reader);
                if (channels == null) throw new JsonSerializationException("色合計がありません。");
                return new WaxColorTotals(channels.R, channels.G, channels.B);
            }
        }

        private static readonly JsonSerializerSettings Settings = new()
        {
            Converters = { new ColourConverter() },
            FloatParseHandling = FloatParseHandling.Decimal,
            DateParseHandling = DateParseHandling.None,
            ObjectCreationHandling = ObjectCreationHandling.Replace
        };

        internal WaxProductSave(string path = null)
        {
            this.path = path ?? Path.Combine(Application.persistentDataPath, FileName);
        }

        internal WaxProductState Load()
        {
            var data = Read(path) ?? Read(path + ".bak");
            Generation = data?.Generation ?? 0;
            return data?.State ?? new WaxProductState();
        }

        private static SaveData Read(string file)
        {
            if (!File.Exists(file)) return null;
            try
            {
                var data = JsonConvert.DeserializeObject<SaveData>(File.ReadAllText(file), Settings);
                return data?.Version == CurrentVersion && data.Generation > 0 ? data : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        internal static void RetrySave(Action operation, Func<bool> alreadySaved)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    if (attempt > 1 && alreadySaved()) return;
                    operation();
                    return;
                }
                catch (IOException)
                {
                    if (attempt == 5) throw;
                    Thread.Sleep(50 << (attempt - 1));
                }
            }
        }

        internal void Save(WaxProductState state)
        {
            string temporary = path + ".tmp";
            string json = null;
            long generation = 0;
            string backup = null;

            void Write()
            {
                // 壊れた本体で正常なバックアップを上書きしない。
                if (json == null)
                {
                    var current = Read(path);
                    var previous = current ?? Read(path + ".bak");
                    generation = checked((previous?.Generation ?? 0) + 1);
                    backup = current == null ? null : path + ".bak";
                    json = JsonConvert.SerializeObject(new SaveData
                    {
                        Version = CurrentVersion,
                        Generation = generation,
                        State = state
                    }, Settings);
                }

                File.WriteAllText(temporary, json);
                if (File.Exists(path))
                    File.Replace(temporary, path, backup);
                else
                    File.Move(temporary, path);
            }

            bool AlreadySaved()
            {
                if (json == null) return false;
                try
                {
                    // 世代と状態を含む保存内容が一致すれば、置換を繰り返さない。
                    return File.ReadAllText(path) == json;
                }
                catch (FileNotFoundException)
                {
                    return false;
                }
            }

            try
            {
                RetrySave(Write, AlreadySaved);
                Generation = generation;
            }
            finally
            {
                if (json != null) File.Delete(temporary);
            }
        }

        internal static string Snapshot(WaxProductState state) => JsonConvert.SerializeObject(state, Settings);

        internal static void Restore(WaxProductState state, string snapshot)
            => JsonConvert.PopulateObject(snapshot, state, Settings);
    }
}
