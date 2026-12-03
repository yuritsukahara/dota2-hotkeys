using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Xml.Linq;

namespace Dota2Hotkeys
{
    internal static class Language
    {
        static readonly Dictionary<string, XElement> Messages = ReadMessages();
        static Language() { Culture = CultureInfo.GetCultureInfo("pt-BR"); }
        public static CultureInfo Culture { get; private set; }
        public static bool English { get { return Culture.Name == "en-US"; } }

        static Dictionary<string, XElement> ReadMessages()
        {
            using (var stream = typeof(Language).Assembly.GetManifestResourceStream("Messages.xml"))
                return XElement.Load(stream).Elements("message").ToDictionary(e => (string)e.Attribute("id"));
        }

        public static string ReadPreference(string file)
        {
            try { if (File.Exists(file) && File.ReadAllText(file).Trim() == "en-US") return "en-US"; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            return "pt-BR";
        }

        public static void SavePreference(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, Culture.Name);
                if (File.Exists(file)) File.Replace(temporary, file, null);
                else File.Move(temporary, file);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public static void Apply(Window window, string cultureName)
        {
            Culture = CultureInfo.GetCultureInfo(cultureName);
            Thread.CurrentThread.CurrentUICulture = Culture;
            window.Language = XmlLanguage.GetLanguage(Culture.IetfLanguageTag);
            foreach (var pair in Messages) window.Resources["Text." + pair.Key] = Get(pair.Key);
        }

        public static string Get(string id, params object[] args)
        {
            string format = (string)Messages[id].Attribute(English ? "en" : "pt");
            return args.Length == 0 ? format : String.Format(Culture, format, args);
        }

        // Keep app-generated errors translatable while they remain visible in the status bar.
        public static Exception Error(string key, Func<string, Exception> create, params object[] args)
        {
            Func<string> message = () => Get(key, args);
            var exception = create(message());
            exception.Data["Dota2Hotkeys.Message"] = message;
            return exception;
        }

        public static string Describe(Exception error)
        {
            var message = error.Data["Dota2Hotkeys.Message"] as Func<string>;
            return message == null ? error.Message : message();
        }
    }
}
