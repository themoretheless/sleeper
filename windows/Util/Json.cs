using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace Sleeper
{
    internal sealed class JsonException : Exception
    {
        public JsonException(string message) : base(message)
        {
        }

        public JsonException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    internal static class Json
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer
        {
            MaxJsonLength = int.MaxValue,
            RecursionLimit = 100
        };

        public static string Serialize(object value)
        {
            try
            {
                return Serializer.Serialize(value);
            }
            catch (Exception ex)
            {
                throw new JsonException("не удалось сериализовать JSON", ex);
            }
        }

        public static string Pretty(object value)
        {
            var builder = new StringBuilder();
            WritePretty(builder, value, 0);
            return builder.ToString();
        }

        public static Dictionary<string, object> ParseObject(string text)
        {
            object parsed = Parse(text);
            var dictionary = parsed as Dictionary<string, object>;
            if (dictionary == null)
            {
                throw new JsonException("ожидался JSON-объект");
            }

            return dictionary;
        }

        public static object Parse(string text)
        {
            if (text == null)
            {
                throw new JsonException("пустой JSON");
            }

            try
            {
                return Serializer.DeserializeObject(text);
            }
            catch (JsonException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new JsonException("некорректный JSON: " + ex.Message, ex);
            }
        }

        public static object Get(Dictionary<string, object> obj, string key)
        {
            if (obj == null || key == null)
            {
                return null;
            }

            object value;
            return obj.TryGetValue(key, out value) ? value : null;
        }

        public static Dictionary<string, object> GetObject(Dictionary<string, object> obj, string key)
        {
            return Get(obj, key) as Dictionary<string, object>;
        }

        public static List<object> GetArray(Dictionary<string, object> obj, string key)
        {
            object value = Get(obj, key);
            if (value == null)
            {
                return null;
            }

            var result = new List<object>();
            var array = value as object[];
            if (array != null)
            {
                result.AddRange(array);
                return result;
            }

            var list = value as IList;
            if (list != null)
            {
                foreach (object item in list)
                {
                    result.Add(item);
                }

                return result;
            }

            return null;
        }

        public static string GetString(Dictionary<string, object> obj, string key, string fallback = null)
        {
            object value = Get(obj, key);
            return value as string ?? fallback;
        }

        public static string GetStringOrNull(Dictionary<string, object> obj, string key)
        {
            return GetString(obj, key, null);
        }

        public static double GetDouble(Dictionary<string, object> obj, string key, double fallback)
        {
            double parsed;
            return TryGetDouble(Get(obj, key), out parsed) ? parsed : fallback;
        }

        public static double? GetNullableDouble(Dictionary<string, object> obj, string key)
        {
            double parsed;
            return TryGetDouble(Get(obj, key), out parsed) ? parsed : (double?)null;
        }

        public static int GetInt(Dictionary<string, object> obj, string key, int fallback)
        {
            int parsed;
            return TryGetInt(Get(obj, key), out parsed) ? parsed : fallback;
        }

        public static int? GetNullableInt(Dictionary<string, object> obj, string key)
        {
            int parsed;
            return TryGetInt(Get(obj, key), out parsed) ? parsed : (int?)null;
        }

        public static bool GetBool(Dictionary<string, object> obj, string key, bool fallback)
        {
            bool parsed;
            return TryGetBool(Get(obj, key), out parsed) ? parsed : fallback;
        }

        public static bool? GetNullableBool(Dictionary<string, object> obj, string key)
        {
            bool parsed;
            return TryGetBool(Get(obj, key), out parsed) ? parsed : (bool?)null;
        }

        public static bool TryGetDouble(object value, out double result)
        {
            result = 0;
            if (value == null)
            {
                return false;
            }

            if (value is double)
            {
                result = (double)value;
                return true;
            }

            if (value is float)
            {
                result = (float)value;
                return true;
            }

            if (value is decimal)
            {
                result = (double)(decimal)value;
                return true;
            }

            if (value is int || value is long || value is short || value is byte || value is sbyte)
            {
                result = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return true;
            }

            if (value is string)
            {
                return double.TryParse((string)value, NumberStyles.Float, CultureInfo.InvariantCulture,
                    out result);
            }

            return false;
        }

        public static bool TryGetInt(object value, out int result)
        {
            result = 0;
            double number;
            if (!TryGetDouble(value, out number))
            {
                return false;
            }

            if (number < int.MinValue || number > int.MaxValue)
            {
                return false;
            }

            result = (int)Math.Round(number);
            return true;
        }

        public static bool TryGetBool(object value, out bool result)
        {
            result = false;
            if (value == null)
            {
                return false;
            }

            if (value is bool)
            {
                result = (bool)value;
                return true;
            }

            if (value is string)
            {
                string text = ((string)value).Trim();
                if (bool.TryParse(text, out result))
                {
                    return true;
                }

                if (text == "1")
                {
                    result = true;
                    return true;
                }

                if (text == "0")
                {
                    result = false;
                    return true;
                }
            }

            if (value is int || value is long || value is double || value is decimal)
            {
                result = Convert.ToDouble(value, CultureInfo.InvariantCulture) != 0;
                return true;
            }

            return false;
        }

        private static void WritePretty(StringBuilder builder, object value, int indent)
        {
            if (value == null)
            {
                builder.Append("null");
                return;
            }

            var text = value as string;
            if (text != null)
            {
                builder.Append(Serialize(text));
                return;
            }

            if (value is bool)
            {
                builder.Append((bool)value ? "true" : "false");
                return;
            }

            if (value is int || value is long || value is short || value is byte || value is sbyte ||
                value is uint || value is ulong || value is ushort || value is float || value is double ||
                value is decimal)
            {
                builder.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }

            var dictionary = value as IDictionary<string, object>;
            if (dictionary != null)
            {
                if (dictionary.Count == 0)
                {
                    builder.Append("{}");
                    return;
                }

                builder.Append('{').AppendLine();
                int index = 0;
                foreach (KeyValuePair<string, object> pair in dictionary)
                {
                    Indent(builder, indent + 1);
                    builder.Append(Serialize(pair.Key)).Append(": ");
                    WritePretty(builder, pair.Value, indent + 1);
                    if (++index < dictionary.Count)
                    {
                        builder.Append(',');
                    }

                    builder.AppendLine();
                }

                Indent(builder, indent);
                builder.Append('}');
                return;
            }

            var enumerable = value as IEnumerable;
            if (enumerable != null)
            {
                var items = new List<object>();
                foreach (object item in enumerable)
                {
                    items.Add(item);
                }

                if (items.Count == 0)
                {
                    builder.Append("[]");
                    return;
                }

                builder.Append('[').AppendLine();
                for (int i = 0; i < items.Count; i++)
                {
                    Indent(builder, indent + 1);
                    WritePretty(builder, items[i], indent + 1);
                    if (i + 1 < items.Count)
                    {
                        builder.Append(',');
                    }

                    builder.AppendLine();
                }

                Indent(builder, indent);
                builder.Append(']');
                return;
            }

            builder.Append(Serialize(value));
        }

        private static void Indent(StringBuilder builder, int level)
        {
            builder.Append(' ', level * 2);
        }
    }
}
