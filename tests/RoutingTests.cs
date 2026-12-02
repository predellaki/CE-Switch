using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SearchToChrome;

internal static class RoutingTests
{
    private static int checks;

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW([MarshalAs(UnmanagedType.LPWStr)] string commandLine, out int argc);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr allocation);

    private static int Main()
    {
        try
        {
            string normal = "https://www.bing.com/search?q=%ED%95%9C%EA%B8%80%EC%98%88%EC%A0%9C&form=WSBEDG&filters=tnTID%3A%22AA%22";
            const string googleKorean = "https://www.google.com/search?q=%ED%95%9C%EA%B8%80%EC%98%88%EC%A0%9C";
            Accept(new[] { "--single-argument", "microsoft-edge:" + normal }, googleKorean, "direct Windows form drops Bing filters");
            foreach (string form in new[] { "WSBEDG", "WSSHRH", "WSHBSH", "WSBREC", "WSQFSH", "wsbedg" })
            {
                string value = "https://bing.com/search?q=test&form=" + form;
                Accept(new[] { "microsoft-edge:" + value }, "https://www.google.com/search?q=test", "form " + form);
            }
            string pc = "http://www.bing.com/search?q=test&PC=WSBQUF";
            Accept(new[] { "microsoft-edge:" + pc }, "https://www.google.com/search?q=test", "Windows PC marker");
            string unicode = "https://www.bing.com/search?q=한글예제+검색&form=WSBEDG";
            Accept(new[] { "microsoft-edge:" + unicode }, googleKorean + "%20%EA%B2%80%EC%83%89", "Korean and form-query space preserved");
            string encoded = "https://www.bing.com/search?q=C%2B%2B+%26+%2526&custom=%252B&form=WSBEDG";
            const string googleEncoded = "https://www.google.com/search?q=C%2B%2B%20%26%20%2526";
            Accept(new[] { "microsoft-edge:" + encoded }, googleEncoded, "literal plus ampersand and percent sequence preserved");
            Accept(new[] { Wrapper(encoded, "Microsoft.Windows.Search_cw5n1h2txyewy") }, googleEncoded, "wrapper exactly one decode before inner form query");
            string withoutForm = "https://www.bing.com/search?q=한글%2B%26+percent%25";
            const string googleWithoutForm = "https://www.google.com/search?q=%ED%95%9C%EA%B8%80%2B%26%20percent%25";
            Accept(new[] { "--edge-redirect=Windows.Protocol", Wrapper(withoutForm, "MicrosoftWindows.Client.CBS_cw5n1h2txyewy") }, googleWithoutForm, "CBS confirmed context");
            Accept(new[] { Wrapper(withoutForm, "Microsoft.Windows.Search_cw5n1h2txyewy").Replace("microsoft-edge:?", "microsoft-edge:///?") }, googleWithoutForm, "triple slash wrapper");
            string flagInTerm = "https://www.bing.com/search?q=--app-id%3Dnetflix+--type%3Drenderer&form=WSBEDG";
            Accept(new[] { "microsoft-edge:" + flagInTerm }, "https://www.google.com/search?q=--app-id%3Dnetflix%20--type%3Drenderer", "query text is not a command option");
            // Shape observed in the taskbar capture; all fixture identifiers are synthetic.
            string taskbarUrl = "https://www.bing.com/search?q=%ED%95%9C%EA%B8%80%EC%98%88%EC%A0%9C+%2B+%26+%2526&form=WSQFSH&qs=HS&PC=WSBQUF";
            string taskbarRequest = SearchBoxWrapper(taskbarUrl);
            string googleTaskbar = googleKorean + "%20%2B%20%26%20%2526";
            Accept(new[] { "--single-argument", taskbarRequest }, googleTaskbar, "captured taskbar search term preserved without tracking");
            Accept(new[] { SearchBoxWrapper(withoutForm) }, googleWithoutForm, "SearchBox source confirms context without form");
            Accept(new[] { taskbarRequest + "&launchContext1=Microsoft.Windows.Search_cw5n1h2txyewy" }, googleTaskbar, "matching source and context");
            Accept(new[] { "microsoft-edge:https://www.bing.com/search?q=site%3Aexample.com+%22exact+phrase%22+-ads&form=WSBEDG" },
                "https://www.google.com/search?q=site%3Aexample.com%20%22exact%20phrase%22%20-ads", "search operators and quotes preserved");
            Accept(new[] { SearchBoxWrapper("https://www.bing.com/search?q=%F0%9F%94%8D+한글&PC=WSBQUF") },
                "https://www.google.com/search?q=%F0%9F%94%8D%20%ED%95%9C%EA%B8%80", "emoji and Korean preserved");
            Accept(new[] { "microsoft-edge:https://www.bing.com/search?q=%25ED%2595%259C&form=WSBEDG" },
                "https://www.google.com/search?q=%25ED%2595%259C", "literal percent-encoded text is not decoded recursively");
            Accept(new[] { "microsoft-edge:https://www.bing.com/search?q=%2B%2B+%2B&form=WSBEDG" },
                "https://www.google.com/search?q=%2B%2B%20%2B", "raw plus is space and encoded plus stays plus");
            Accept(new[] { "microsoft-edge:https://www.bing.com/search?q=++term++&form=WSBEDG" },
                "https://www.google.com/search?q=%20%20term%20%20", "meaningful term retains surrounding spaces");
            string longTerm = new String('x', 40000);
            Accept(new[] { "microsoft-edge:https://www.bing.com/search?q=" + longTerm + "+end%2B%26&form=WSBEDG" },
                "https://www.google.com/search?q=" + longTerm + "%20end%2B%26", "long search exceeds single EscapeDataString call limit");
            string longBeforeEmoji = new String('a', 15999);
            string longAfterEmoji = new String('b', 20000);
            Accept(new[] { "microsoft-edge:https://www.bing.com/search?q=" + longBeforeEmoji + "🔍" + longAfterEmoji + "&form=WSBEDG" },
                "https://www.google.com/search?q=" + longBeforeEmoji + "%F0%9F%94%8D" + longAfterEmoji, "encoding chunk boundary does not split emoji");

            AcceptBing(new[] { "--single-argument", "microsoft-edge:" + normal }, normal, "default keeps Bing filters");
            AcceptBing(new[] { "microsoft-edge:" + unicode }, unicode, "default preserves literal Korean and plus");
            AcceptBing(new[] { "microsoft-edge:" + encoded }, encoded, "default preserves escapes and tracking");
            AcceptBing(new[] { Wrapper(encoded, "Microsoft.Windows.Search_cw5n1h2txyewy") }, encoded, "default unwraps exactly once");
            AcceptBing(new[] { "--single-argument", taskbarRequest }, taskbarUrl, "default actual taskbar wrapper");
            AcceptBing(new[] { "--edge-redirect=Windows.Protocol", Wrapper(withoutForm, "MicrosoftWindows.Client.CBS_cw5n1h2txyewy") }, withoutForm, "default known CBS context");
            AcceptBing(new[] { Wrapper(withoutForm, "Microsoft.Windows.Search_cw5n1h2txyewy").Replace("microsoft-edge:?", "microsoft-edge:///?") }, withoutForm, "default triple slash wrapper");
            AcceptBing(new[] { "microsoft-edge:" + pc }, pc, "default retains original HTTP scheme");
            string spelling = "https://www.bing.com/search?PC=WSBQUF&custom=%252b&q=A+B%2bC%26D&form=WSQFSH#result";
            AcceptBing(new[] { SearchBoxWrapper(spelling) }, spelling, "default preserves order escape case and fragment");
            string literalPercent = "https://www.bing.com/search?q=%25ED%2595%259C&form=WSBEDG";
            AcceptBing(new[] { SearchBoxWrapper(literalPercent) }, literalPercent, "default does not recursively decode search text");
            string longBing = "https://www.bing.com/search?q=" + longTerm + "+end%2B%26&form=WSBEDG";
            AcceptBing(new[] { "microsoft-edge:" + longBing }, longBing, "default long URL is not reconstructed");
            Accept(new[] { taskbarRequest }, googleTaskbar, "Google after Bing call has no cached mode");
            AcceptBing(new[] { taskbarRequest }, taskbarUrl, "Bing immediately after Google preserves original");
            Accept(new[] { taskbarRequest }, googleTaskbar, "Google can be selected again on next call");
            Reject(new[] { taskbarRequest.Replace("source=WindowsSearchBox", "source=OtherApplication") }, "unknown wrapper source");
            Reject(new[] { taskbarRequest.Replace("source=WindowsSearchBox", "source=WindowsSearchBoxExtra") }, "source prefix is not exact");
            Reject(new[] { taskbarRequest + "&launchContext1=Unrelated.Application" }, "SearchBox source cannot override unknown context");
            Reject(new[] { taskbarRequest + "&launchContext1=" }, "SearchBox source cannot override empty context");
            Reject(new[] { Wrapper(normal, "Microsoft.Windows.Search_cw5n1h2txyewy") + "&source=OtherApplication" }, "known context cannot override contradictory source");
            Reject(new[] { "microsoft-edge:?url=" + Uri.EscapeDataString(taskbarUrl) }, "PC marker cannot confirm wrapper without source or context");
            Reject(new[] { SearchBoxWrapper(Uri.EscapeDataString(taskbarUrl)) }, "SearchBox wrapper is decoded once only");
            Reject(new[] { "--app-id=netflix", taskbarRequest }, "SearchBox source cannot override PWA argument");
            Reject(new[] { "--type=renderer", taskbarRequest }, "SearchBox source cannot override renderer argument");

            Reject(null, "null arguments");
            Reject(new string[0], "no arguments");
            Reject(new string[] { null }, "null argument");
            Reject(new[] { "--no-startup-window", "/prefetch:5" }, "background Edge");
            foreach (string option in new[] { "--app-id=netflix", "--app-id", "--app=https://netflix.com", "--app", "--type=renderer", "--type", "--TYPE=gpu-process" })
                Reject(new[] { option, "microsoft-edge:" + normal }, "PWA/child option " + option);
            Reject(new[] { normal }, "ordinary HTTPS");
            Reject(new[] { "microsoft-edge:https://www.bing.com/search?q=manual" }, "Bing without Search marker");
            Reject(new[] { Wrapper(normal, "Unrelated.Application") }, "unknown context");
            Reject(new[] { "microsoft-edge:?url=" + Uri.EscapeDataString(normal) }, "missing wrapper context");
            Reject(new[] { "microsoft-edge:https://www.bing.com.evil.example/search?q=test&form=WSBEDG" }, "suffix host");
            Reject(new[] { "microsoft-edge:https://bing.com@evil.example/search?q=test&form=WSBEDG" }, "userinfo spoof");
            Reject(new[] { "microsoft-edge:https://user@bing.com/search?q=test&form=WSBEDG" }, "userinfo rejected");
            Reject(new[] { "microsoft-edge:https://www.bing.com:8443/search?q=test&form=WSBEDG" }, "nondefault port");
            Reject(new[] { "microsoft-edge:https://www.bing.com/images/search?q=test&form=WSBEDG" }, "not web search path");
            Reject(new[] { "microsoft-edge:https://www.bing.com/search?form=WSBEDG" }, "no search term");
            Reject(new[] { "microsoft-edge:https://www.bing.com/search?q=&form=WSBEDG" }, "empty search term");
            Reject(new[] { "microsoft-edge:https://www.bing.com/search?q=%20&form=WSBEDG" }, "whitespace search term");
            Reject(new[] { "microsoft-edge:https://www.bing.com/search?q=+++&form=WSBEDG" }, "form-query whitespace search term");
            Reject(new[] { "microsoft-edge:https://www.bing.com/search?q=one&q=two&form=WSBEDG" }, "ambiguous query");
            Reject(new[] { Wrapper(normal, "Microsoft.Windows.Search_cw5n1h2txyewy") + "&URL=" + Uri.EscapeDataString(normal) }, "duplicate wrapper URL");
            Reject(new[] { "microsoft-edge:" + normal, "microsoft-edge:" + normal }, "multiple protocol URLs");
            Reject(new[] { "microsoft-edge:" + normal, "https://example.com" }, "mixed navigation URLs");
            Reject(new[] { "microsoft-edge:file:///C:/Windows/notepad.exe" }, "nonweb scheme");
            Reject(new[] { "microsoft-edge:https://www.bing.com/search?q=%ZZ&form=WSBEDG" }, "invalid percent escape");
            Reject(new[] { "microsoft-edge:https://www.bing.com/search?q=%0A&form=WSBEDG" }, "encoded control character");
            Reject(new[] { "microsoft-edge:https://www.bing.com/search?q=test\n&form=WSBEDG" }, "literal control character");
            Reject(new[] { "microsoft-edge:https://www.bing.com\\evil/search?q=test&form=WSBEDG" }, "backslash URL confusion");
            Reject(new[] { Wrapper("https://example.com/search?q=test", "Microsoft.Windows.Search_cw5n1h2txyewy") }, "confirmed context still requires Bing");
            Reject(new[] { "microsoft-edge:?launchContext1=Microsoft.Windows.Search_cw5n1h2txyewy&url=" + Uri.EscapeDataString(Uri.EscapeDataString(normal)) }, "no recursive decoding");

            string[] quoteCases = new[] { "", "plain", "has spaces", "한글 검색", "\"", "before\"after", "C:\\path with spaces\\", "a\\\"b", "a\\\\\"b", "a\\\\", normal, "&|<>()^% !", "line\r\nnext", "--app-id=literal" };
            foreach (string value in quoteCases) CheckQuoting(value);
            // Compare against Windows' parser, not a second copy of our quoting code.
            Random random = new Random(73491);
            const string alphabet = "abc ABC\t\\\"한&%";
            for (int i = 0; i < 24; i++)
            {
                char[] chars = new char[random.Next(0, 40)];
                for (int j = 0; j < chars.Length; j++) chars[j] = alphabet[random.Next(alphabet.Length)];
                CheckQuoting(new String(chars));
            }
            Console.WriteLine("PASS: " + checks + " routing and native Windows argument round-trip checks.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL after " + checks + " checks: " + error.Message);
            return 1;
        }
    }

    private static string Wrapper(string url, string context)
    {
        return "microsoft-edge:?launchContext1=" + Uri.EscapeDataString(context) + "&url=" + Uri.EscapeDataString(url);
    }

    private static string SearchBoxWrapper(string url)
    {
        return "microsoft-edge:?url=" + Uri.EscapeDataString(url) +
            "&timestamp=1000000000000&source=WindowsSearchBox&campaign=addedgeprot&medium=AutoSuggest&cid=TEST-CLIENT&upn=REDACTED";
    }

    private static void Accept(string[] args, string expected, string name)
    {
        string actual;
        if (!SearchRouting.TryGetWebSearchUrl(args, true, out actual) || actual != expected)
            throw new Exception(name + ": expected " + expected + ", got " + actual);
        checks++;
    }

    private static void AcceptBing(string[] args, string expected, string name)
    {
        string actual;
        if (!SearchRouting.TryGetWebSearchUrl(args, false, out actual) || actual != expected)
            throw new Exception(name + ": false mode must preserve exact Bing URL");
        checks++;
        if (!SearchRouting.TryGetWebSearchUrl(args, out actual) || actual != expected)
            throw new Exception(name + ": default overload must preserve exact Bing URL");
        checks++;
    }

    private static void Reject(string[] args, string name)
    {
        foreach (bool useGoogle in new[] { false, true })
        {
            string actual;
            if (SearchRouting.TryGetWebSearchUrl(args, useGoogle, out actual) || actual != null)
                throw new Exception(name + ": request should stay with the original handler, useGoogle=" + useGoogle);
            checks++;
        }
    }

    private static void CheckQuoting(string value)
    {
        int count;
        IntPtr memory = CommandLineToArgvW("probe.exe " + SearchRouting.QuoteArgument(value) + " sentinel", out count);
        if (memory == IntPtr.Zero) throw new Exception("CommandLineToArgvW failed");
        try
        {
            string parsed = count > 1 ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(memory, IntPtr.Size)) : null;
            string sentinel = count > 2 ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(memory, IntPtr.Size * 2)) : null;
            if (count != 3 || parsed != value || sentinel != "sentinel") throw new Exception("Windows argument round-trip mismatch");
            checks++;
        }
        finally { LocalFree(memory); }
    }
}
