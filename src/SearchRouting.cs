using System;
using System.Collections.Generic;
using System.Text;

namespace SearchToChrome
{
    // Deliberately narrow: callers retain the original command for every false result.
    internal static class SearchRouting
    {
        private const string EdgePrefix = "microsoft-edge:";

        public static bool TryGetWebSearchUrl(string[] args, out string url)
        {
            return TryGetWebSearchUrl(args, false, out url);
        }

        public static bool TryGetWebSearchUrl(string[] args, bool useGoogle, out string url)
        {
            url = null;
            if (args == null || args.Length == 0) return false;

            string request = null;
            foreach (string arg in args)
            {
                if (arg == null || HasControlCharacters(arg) || IsAppArgument(arg)) return false;
                if (arg.StartsWith(EdgePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    if (request != null) return false;
                    request = arg.Substring(EdgePrefix.Length);
                }
                else if (arg.StartsWith("https:", StringComparison.OrdinalIgnoreCase) ||
                         arg.StartsWith("http:", StringComparison.OrdinalIgnoreCase))
                {
                    // Do not choose between a protocol request and another navigation.
                    return false;
                }
            }
            if (String.IsNullOrEmpty(request)) return false;

            bool searchContext = false;
            string destination = request;
            if (request.StartsWith("?", StringComparison.Ordinal) ||
                request.StartsWith("///?", StringComparison.Ordinal))
            {
                int queryStart = request.IndexOf('?');
                Dictionary<string, string> wrapper;
                if (!TryParseQuery(request.Substring(queryStart + 1), out wrapper)) return false;
                string context;
                string source;
                bool hasContext = wrapper.TryGetValue("launchContext1", out context);
                bool hasSource = wrapper.TryGetValue("source", out source);
                bool searchBoxSource = String.Equals(source, "WindowsSearchBox", StringComparison.Ordinal);
                if (hasContext)
                {
                    // A confirmed source must not override a contradictory context.
                    if (!IsSearchContext(context) || (hasSource && !searchBoxSource)) return false;
                }
                else if (!hasSource || !searchBoxSource)
                {
                    return false;
                }
                if (!wrapper.TryGetValue("url", out destination)) return false;
                searchContext = true;
                // TryParseQuery decoded the outer URL value once. Never decode it again.
            }

            Uri target;
            if (!TryValidateBingSearch(destination, out target)) return false;
            Dictionary<string, string> query;
            if (!TryParseQuery(target.Query.Substring(1), out query, true)) return false;
            string searchTerm;
            if (!query.TryGetValue("q", out searchTerm) || String.IsNullOrWhiteSpace(searchTerm)) return false;

            if (!searchContext)
            {
                string form;
                string pc;
                bool formMatches = query.TryGetValue("form", out form) &&
                    (EqualsIgnoreCase(form, "WSBEDG") || EqualsIgnoreCase(form, "WSSHRH") ||
                     EqualsIgnoreCase(form, "WSHBSH") || EqualsIgnoreCase(form, "WSBREC") ||
                     EqualsIgnoreCase(form, "WSQFSH"));
                bool pcMatches = query.TryGetValue("PC", out pc) && EqualsIgnoreCase(pc, "WSBQUF");
                if (!formMatches && !pcMatches) return false;
            }

            if (!useGoogle)
            {
                // Validation must not normalize the original Bing URL. Keep its query
                // order, tracking fields, escaping, and raw plus signs in default mode.
                url = destination;
                return true;
            }

            // Only the decoded search term crosses to Google; Bing tracking stays behind.
            try
            {
                url = "https://www.google.com/search?q=" + EncodeSearchTerm(searchTerm);
            }
            catch (UriFormatException)
            {
                return false;
            }
            return true;
        }

        public static string QuoteArgument(string value)
        {
            if (value == null) throw new ArgumentNullException("value");
            // Windows CommandLineToArgvW / CRT quoting, including a trailing backslash.
            StringBuilder result = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\')
                {
                    slashes++;
                    continue;
                }
                if (c == '"')
                {
                    result.Append('\\', slashes * 2 + 1);
                    result.Append(c);
                }
                else
                {
                    result.Append('\\', slashes);
                    result.Append(c);
                }
                slashes = 0;
            }
            result.Append('\\', slashes * 2);
            result.Append('"');
            return result.ToString();
        }

        private static bool IsAppArgument(string arg)
        {
            return IsOption(arg, "--app-id") || IsOption(arg, "--app") || IsOption(arg, "--type");
        }

        private static bool IsOption(string arg, string option)
        {
            return EqualsIgnoreCase(arg, option) || arg.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSearchContext(string value)
        {
            return EqualsIgnoreCase(value, "Microsoft.Windows.Search_cw5n1h2txyewy") ||
                   EqualsIgnoreCase(value, "MicrosoftWindows.Client.CBS_cw5n1h2txyewy");
        }

        private static bool TryValidateBingSearch(string value, out Uri target)
        {
            target = null;
            if (String.IsNullOrEmpty(value) || value != value.Trim() || HasControlCharacters(value) ||
                value.IndexOf('\\') >= 0 || !HasValidPercentEscapes(value)) return false;
            if (!Uri.TryCreate(value, UriKind.Absolute, out target)) return false;
            if (target.Scheme != Uri.UriSchemeHttps && target.Scheme != Uri.UriSchemeHttp) return false;
            if (!EqualsIgnoreCase(target.Host, "www.bing.com") && !EqualsIgnoreCase(target.Host, "bing.com")) return false;
            return target.UserInfo.Length == 0 && target.IsDefaultPort &&
                   target.AbsolutePath == "/search" && target.Query.Length > 1;
        }

        private static bool TryParseQuery(string value, out Dictionary<string, string> values, bool formQuery = false)
        {
            values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in value.Split('&'))
            {
                if (part.Length == 0) continue;
                int separator = part.IndexOf('=');
                string name = separator < 0 ? part : part.Substring(0, separator);
                string item = separator < 0 ? String.Empty : part.Substring(separator + 1);
                if (!HasValidPercentEscapes(name) || !HasValidPercentEscapes(item)) return false;
                try
                {
                    // Only the inner form query uses '+' for a space. Replace it before
                    // percent-decoding so an encoded %2B remains a literal plus sign.
                    if (formQuery)
                    {
                        name = name.Replace('+', ' ');
                        item = item.Replace('+', ' ');
                    }
                    name = Uri.UnescapeDataString(name);
                    item = Uri.UnescapeDataString(item);
                }
                catch (UriFormatException)
                {
                    return false;
                }
                if (HasControlCharacters(name) || HasControlCharacters(item)) return false;
                // Ambiguous duplicate query keys are left to the original handler.
                if (values.ContainsKey(name)) return false;
                values.Add(name, item);
            }
            return true;
        }

        private static string EncodeSearchTerm(string value)
        {
            // .NET Framework limits EscapeDataString's input length. Reuse its UTF-8
            // encoder in bounded chunks, without splitting a UTF-16 surrogate pair.
            StringBuilder encoded = new StringBuilder();
            for (int offset = 0; offset < value.Length; )
            {
                int count = Math.Min(16000, value.Length - offset);
                if (offset + count < value.Length && Char.IsHighSurrogate(value[offset + count - 1])) count--;
                encoded.Append(Uri.EscapeDataString(value.Substring(offset, count)));
                offset += count;
            }
            return encoded.ToString();
        }

        private static bool HasValidPercentEscapes(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] != '%') continue;
                if (i + 2 >= value.Length || !IsHex(value[i + 1]) || !IsHex(value[i + 2])) return false;
                i += 2;
            }
            return true;
        }

        private static bool IsHex(char value)
        {
            return (value >= '0' && value <= '9') || (value >= 'a' && value <= 'f') || (value >= 'A' && value <= 'F');
        }

        private static bool HasControlCharacters(string value)
        {
            foreach (char c in value) if (Char.IsControl(c)) return true;
            return false;
        }

        private static bool EqualsIgnoreCase(string left, string right)
        {
            return String.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}
