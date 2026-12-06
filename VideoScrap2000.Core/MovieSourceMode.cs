using System.Text.Json.Serialization;

namespace MovieScrap2000;

[JsonConverter(typeof(JsonStringEnumConverter<MovieSourceMode>))]
public enum MovieSourceMode { File, Folder }
