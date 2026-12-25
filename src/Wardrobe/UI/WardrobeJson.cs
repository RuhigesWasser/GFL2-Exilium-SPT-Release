using System;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
namespace Gfl2.Destroyer {
    internal static class WardrobeJson {
        private sealed class Fields : DefaultContractResolver {
            protected override List<MemberInfo> GetSerializableMembers(Type t) {
                return t.GetFields(BindingFlags.Instance|BindingFlags.Public).Where(f=>!f.IsNotSerialized).Cast<MemberInfo>().ToList();
            }
        }
        private static readonly JsonSerializerSettings Options = new JsonSerializerSettings { ContractResolver = new Fields(), TypeNameHandling = TypeNameHandling.None, ObjectCreationHandling = ObjectCreationHandling.Replace };
        internal static T FromJson<T>(string s) => JsonConvert.DeserializeObject<T>(s, Options);
        internal static string ToJson(object o) => JsonConvert.SerializeObject(o,Options);
    }
}
