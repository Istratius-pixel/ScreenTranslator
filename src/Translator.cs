using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenTranslator
{
    public sealed class TranslationResult
    {
        public string Text = string.Empty;
        public string DetectedLanguage = string.Empty;
        public string Provider = string.Empty;
    }

    // Провайдеры перевода. Бесплатные (Google, MyMemory) работают без ключей и сами определяют язык.
    internal static class Translator
    {
        public const string ProviderAuto = "auto";
        public const string ProviderGoogle = "google";
        public const string ProviderMyMemory = "mymemory";
        public const string ProviderDeepL = "deepl";
        public const string ProviderYandex = "yandex";
        public const string ProviderOpenAi = "openai";

        public static readonly string[] ProviderKeys = { ProviderAuto, ProviderGoogle, ProviderMyMemory, ProviderDeepL, ProviderYandex, ProviderOpenAi };
        public static readonly string[] ProviderNames =
        {
            "Авто (Google → MyMemory)", "Google (бесплатно)", "MyMemory (бесплатно, лимит 500 симв.)",
            "DeepL API", "Yandex Cloud Translate", "LLM (OpenAI-совместимый API)"
        };

        private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
        private static HttpClient _http;
        private static readonly object Sync = new object();

        private static HttpClient Http
        {
            get
            {
                if (_http != null) return _http;
                lock (Sync)
                {
                    if (_http != null) return _http;
                    try
                    {
                        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
                    }
                    catch (Exception ex)
                    {
                        Log.Error("TLS setup", ex);
                    }
                    var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
                    var client = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
                    client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
                    _http = client;
                    return _http;
                }
            }
        }

        public static string ProviderName(string key)
        {
            int i = Array.IndexOf(ProviderKeys, key);
            return i >= 0 ? ProviderNames[i] : key;
        }

        public static string ShortProviderName(string key)
        {
            switch (key)
            {
                case ProviderGoogle: return "Google";
                case ProviderMyMemory: return "MyMemory";
                case ProviderDeepL: return "DeepL";
                case ProviderYandex: return "Yandex";
                case ProviderOpenAi: return "LLM";
                default: return "Авто";
            }
        }

        public static async Task<TranslationResult> TranslateAsync(string text, TargetLanguage target, Settings settings, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Нет текста для перевода.");
            if (settings.Provider == ProviderAuto)
            {
                Exception last = null;
                foreach (string p in new[] { ProviderGoogle, ProviderMyMemory })
                {
                    try
                    {
                        return await TranslateCoreAsync(text, target, p, settings, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        Log.Error("translator " + p, ex);
                    }
                }
                throw last ?? new Exception("Перевод недоступен.");
            }
            return await TranslateCoreAsync(text, target, settings.Provider, settings, ct);
        }

        private static async Task<TranslationResult> TranslateCoreAsync(string text, TargetLanguage target, string provider, Settings s, CancellationToken ct)
        {
            switch (provider)
            {
                case ProviderGoogle: return await GoogleAsync(text, target, ct);
                case ProviderMyMemory: return await MyMemoryAsync(text, target, ct);
                case ProviderDeepL: return await DeepLAsync(text, target, s, ct);
                case ProviderYandex: return await YandexAsync(text, target, s, ct);
                case ProviderOpenAi: return await OpenAiAsync(text, target, s, ct);
                default: throw new ArgumentException("Неизвестный провайдер перевода: " + provider);
            }
        }

        private static async Task<string> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                limit.CancelAfter(Timeout);
                using (HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, limit.Token).ConfigureAwait(false))
                {
                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                        throw new Exception("HTTP " + (int)response.StatusCode + " от " + request.RequestUri.Host + ": " + Trim(body));
                    return body;
                }
            }
        }

        private static string Trim(string s)
        {
            if (s == null) return string.Empty;
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 160 ? s.Substring(0, 160) + "…" : s;
        }

        private static HttpRequestMessage JsonRequest(string url, string json, string authorization)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (!string.IsNullOrEmpty(authorization)) request.Headers.TryAddWithoutValidation("Authorization", authorization);
            return request;
        }

        // Google (endpoint расширения Chrome): [[ "перевод", "en" ]], язык определяется сам.
        private static async Task<TranslationResult> GoogleAsync(string text, TargetLanguage target, CancellationToken ct)
        {
            string url = "https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl=auto&tl=" + Uri.EscapeDataString(target.Code);
            string query = Uri.EscapeDataString(text);
            string body;
            if (query.Length <= 1500)
            {
                body = await SendAsync(new HttpRequestMessage(HttpMethod.Get, url + "&q=" + query), ct).ConfigureAwait(false);
            }
            else
            {
                var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("q", text) })
                };
                body = await SendAsync(request, ct).ConfigureAwait(false);
            }

            IList<object> items = Json.Parse(body) as IList<object>;
            if (items == null) throw new Exception("Неожиданный ответ Google: " + Trim(body));
            var sb = new StringBuilder();
            string detected = string.Empty;
            foreach (object item in items)
            {
                IList<object> pair = item as IList<object>;
                if (pair == null || pair.Count < 2) continue;
                string part = Json.Str(pair, 0);
                if (string.IsNullOrEmpty(part)) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(part);
                string d = Json.Str(pair, 1);
                if (!string.IsNullOrEmpty(d)) detected = d;
            }
            if (sb.Length == 0) throw new Exception("Пустой ответ Google: " + Trim(body));
            return new TranslationResult { Text = sb.ToString(), DetectedLanguage = detected, Provider = "Google" };
        }

        // MyMemory: бесплатный, но не более 500 символов на запрос и суточная квота.
        private static async Task<TranslationResult> MyMemoryAsync(string text, TargetLanguage target, CancellationToken ct)
        {
            if (text.Length > 480) text = text.Substring(0, 480);
            string url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(text) + "&langpair=autodetect|" + Uri.EscapeDataString(target.Code);
            string body = await SendAsync(new HttpRequestMessage(HttpMethod.Get, url), ct).ConfigureAwait(false);
            IDictionary<string, object> root = Json.Parse(body) as IDictionary<string, object>;
            IDictionary<string, object> data = Json.Obj(root, "responseData");
            string translated = Json.Str(data, "translatedText");
            double status = Json.Num(root, "responseStatus", 0);
            if (status != 200 || string.IsNullOrEmpty(translated))
                throw new Exception("MyMemory: " + (Json.Str(root, "responseDetails") ?? "status " + status));
            return new TranslationResult
            {
                Text = WebUtility.HtmlDecode(translated),
                DetectedLanguage = Json.Str(data, "detectedLanguage") ?? string.Empty,
                Provider = "MyMemory"
            };
        }

        private static async Task<TranslationResult> DeepLAsync(string text, TargetLanguage target, Settings s, CancellationToken ct)
        {
            string key = (s.ApiKey ?? string.Empty).Trim();
            if (key.Length == 0) throw new Exception("Укажите ключ DeepL API в настройках.");
            if (string.IsNullOrEmpty(target.DeepL)) throw new Exception("DeepL не поддерживает язык «" + target.Name + "».");
            string host = key.EndsWith(":fx") || key.EndsWith(":f") ? "https://api-free.deepl.com" : "https://api.deepl.com";
            var request = new HttpRequestMessage(HttpMethod.Post, host + "/v2/translate")
            {
                Content = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("text", text),
                    new KeyValuePair<string, string>("target_lang", target.DeepL)
                })
            };
            request.Headers.TryAddWithoutValidation("Authorization", "DeepL-Auth-Key " + key);
            string body = await SendAsync(request, ct).ConfigureAwait(false);
            IList<object> translations = Json.Arr(Json.Parse(body) as IDictionary<string, object>, "translations");
            IDictionary<string, object> first = translations != null && translations.Count > 0 ? Json.AsObj(translations[0]) : null;
            if (first == null) throw new Exception("Неожиданный ответ DeepL: " + Trim(body));
            return new TranslationResult
            {
                Text = Json.Str(first, "text") ?? string.Empty,
                DetectedLanguage = Json.Str(first, "detected_source_language") ?? string.Empty,
                Provider = "DeepL"
            };
        }

        private static async Task<TranslationResult> YandexAsync(string text, TargetLanguage target, Settings s, CancellationToken ct)
        {
            string key = (s.ApiKey ?? string.Empty).Trim();
            if (key.Length == 0) throw new Exception("Укажите API-ключ Yandex Cloud в настройках.");
            var payload = new Dictionary<string, object>
            {
                { "targetLanguageCode", target.Yandex },
                { "texts", new List<object> { text } }
            };
            string body = await SendAsync(JsonRequest("https://translate.api.cloud.yandex.net/translate/v2/translate", Json.Stringify(payload), "Api-Key " + key), ct).ConfigureAwait(false);
            IList<object> translations = Json.Arr(Json.Parse(body) as IDictionary<string, object>, "translations");
            IDictionary<string, object> first = translations != null && translations.Count > 0 ? Json.AsObj(translations[0]) : null;
            if (first == null) throw new Exception("Неожиданный ответ Yandex: " + Trim(body));
            return new TranslationResult
            {
                Text = Json.Str(first, "text") ?? string.Empty,
                DetectedLanguage = Json.Str(first, "detectedLanguageCode") ?? string.Empty,
                Provider = "Yandex"
            };
        }

        // Любой OpenAI-совместимый endpoint (/v1/chat/completions): OpenAI, DeepSeek, GLM, локальный LM Studio и т.п.
        private static async Task<TranslationResult> OpenAiAsync(string text, TargetLanguage target, Settings s, CancellationToken ct)
        {
            string baseUrl = (s.ApiUrl ?? string.Empty).Trim();
            if (baseUrl.Length == 0) baseUrl = "https://api.openai.com/v1";
            if (!baseUrl.Contains("://")) baseUrl = "https://" + baseUrl;
            baseUrl = baseUrl.TrimEnd('/');
            if (!baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) baseUrl += "/chat/completions";
            string model = (s.ApiModel ?? string.Empty).Trim();
            if (model.Length == 0) throw new Exception("Укажите имя модели в настройках.");

            string system = "You are a professional translator. Translate the user's message into " + target.EnglishName +
                ". Preserve the original line breaks and formatting. Output only the translation, without comments or quotes.";
            var payload = new Dictionary<string, object>
            {
                { "model", model },
                { "temperature", 0 },
                {
                    "messages",
                    new List<object>
                    {
                        new Dictionary<string, object> { { "role", "system" }, { "content", system } },
                        new Dictionary<string, object> { { "role", "user" }, { "content", text } }
                    }
                }
            };
            string key = (s.ApiKey ?? string.Empty).Trim();
            string body = await SendAsync(JsonRequest(baseUrl, Json.Stringify(payload), key.Length > 0 ? "Bearer " + key : null), ct).ConfigureAwait(false);
            IDictionary<string, object> root = Json.Parse(body) as IDictionary<string, object>;
            IList<object> choices = Json.Arr(root, "choices");
            IDictionary<string, object> choice = choices != null && choices.Count > 0 ? Json.AsObj(choices[0]) : null;
            IDictionary<string, object> message = Json.Obj(choice, "message");
            string content = Json.Str(message, "content");
            if (string.IsNullOrEmpty(content)) throw new Exception("Неожиданный ответ LLM: " + Trim(body));
            return new TranslationResult { Text = content.Trim(), DetectedLanguage = string.Empty, Provider = model };
        }
    }
}
