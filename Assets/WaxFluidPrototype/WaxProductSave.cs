using System;
using System.IO;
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

        internal void Save(WaxProductState state)
        {
            var current = Read(path);
            var previous = current ?? Read(path + ".bak");
            var data = new SaveData
            {
                Version = CurrentVersion,
                Generation = checked((previous?.Generation ?? 0) + 1),
                State = state
            };

            string temporary = path + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonConvert.SerializeObject(data, Settings));
                // 壊れた本体で正常なバックアップを上書きしない。
                if (File.Exists(path))
                    File.Replace(temporary, path, current == null ? null : path + ".bak");
                else
                    File.Move(temporary, path);
                Generation = data.Generation;
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        internal static string Snapshot(WaxProductState state) => JsonConvert.SerializeObject(state, Settings);

        internal static void Restore(WaxProductState state, string snapshot)
            => JsonConvert.PopulateObject(snapshot, state, Settings);
    }
}
