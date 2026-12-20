using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Optional runtime reflection bridge to Mod Configuration Menu v5 (Bannerlord.MBOptionScreen).
    /// Zero compile-time or mandatory runtime dependency on MCMv5, Harmony, ButterLib, or UIExtenderEx:
    /// - When MCMv5 is installed and loaded in the Bannerlord AppDomain, registers CalradiaAI's
    ///   General, Microphone, and Speech Engine (Advanced) groups in Bannerlord's native Mod Options screen.
    /// - When MCMv5 is absent, returns false cleanly and logs once at DEBUG level; the user can still
    ///   configure everything via CalradiaAI's built-in native Gauntlet Settings screen.
    /// </summary>
    internal sealed class McmSettingsBridge : IDisposable
    {
        private const string McmSettingsId = "CalradiaAI_SeferDanismani_v0300";

        private readonly Func<AdvisorOverlayConfig> _getConfig;
        private readonly Action<AdvisorOverlayConfig, bool> _applyConfig;
        private readonly Action _onTestMic;
        private readonly Action _onRefreshDependencies;
        private readonly Func<string[]> _getAvailableMicrophones;
        private readonly GameBridgeLogger _logger;

        private object _registeredGlobalSettings;
        private MethodInfo _unregisterMethod;

        public bool IsRegistered => _registeredGlobalSettings != null;

        public McmSettingsBridge(
            Func<AdvisorOverlayConfig> getConfig,
            Action<AdvisorOverlayConfig, bool> applyConfig,
            Action onTestMic,
            Action onRefreshDependencies,
            Func<string[]> getAvailableMicrophones,
            GameBridgeLogger logger)
        {
            _getConfig = getConfig ?? throw new ArgumentNullException(nameof(getConfig));
            _applyConfig = applyConfig ?? throw new ArgumentNullException(nameof(applyConfig));
            _onTestMic = onTestMic ?? (() => { });
            _onRefreshDependencies = onRefreshDependencies ?? (() => { });
            _getAvailableMicrophones = getAvailableMicrophones ?? (() => Array.Empty<string>());
            _logger = logger;
        }

        public bool TryRegister(Assembly[] loadedAssembliesOverride = null)
        {
            if (IsRegistered)
            {
                return true;
            }

            try
            {
                var assemblies = loadedAssembliesOverride ?? AppDomain.CurrentDomain.GetAssemblies();
                var mcmAssembly = assemblies.FirstOrDefault(a =>
                    string.Equals(a.GetName().Name, "MCMv5", StringComparison.OrdinalIgnoreCase));

                if (mcmAssembly == null)
                {
                    _logger?.Debug("MCMv5 yüklü değil; ayarlar CalradiaAI oyun içi Ayarlar ekranı üzerinden kullanılacak.");
                    return false;
                }

                var baseBuilderType = mcmAssembly.GetType("MCM.Abstractions.FluentBuilder.BaseSettingsBuilder", throwOnError: false);
                var proxyRefOpenType = mcmAssembly.GetType("MCM.Common.ProxyRef`1", throwOnError: false);
                var dropdownOpenType = mcmAssembly.GetType("MCM.Common.Dropdown`1", throwOnError: false);
                var groupBuilderInterface = mcmAssembly.GetType("MCM.Abstractions.FluentBuilder.ISettingsPropertyGroupBuilder", throwOnError: false);
                if (baseBuilderType == null || proxyRefOpenType == null || dropdownOpenType == null || groupBuilderInterface == null)
                {
                    _logger?.Debug("MCMv5 FluentBuilder API beklenen türleri içermiyor; yerleşik Ayarlar ekranı kullanılacak.");
                    return false;
                }

                var createMethod = baseBuilderType.GetMethod("Create", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string) }, null);
                if (createMethod == null)
                {
                    return false;
                }

                var builder = createMethod.Invoke(null, new object[] { McmSettingsId, ModIdentity.DisplayName });
                if (builder == null)
                {
                    return false;
                }

                InvokeIfPresent(builder, "SetFormat", "json2");
                InvokeIfPresent(builder, "SetFolderName", "CalradiaAI");
                InvokeIfPresent(builder, "SetSubFolder", "ModOptions");
                InvokeIfPresent(builder, "WithoutDefaultPreset");

                RegisterGeneralGroup(builder, mcmAssembly, groupBuilderInterface, proxyRefOpenType, dropdownOpenType);
                RegisterMicrophoneGroup(builder, mcmAssembly, groupBuilderInterface, proxyRefOpenType, dropdownOpenType);
                RegisterSpeechEngineGroup(builder, mcmAssembly, groupBuilderInterface, proxyRefOpenType);

                var buildGlobal = builder.GetType().GetMethod("BuildAsGlobal", BindingFlags.Public | BindingFlags.Instance);
                if (buildGlobal == null)
                {
                    return false;
                }

                var globalSettings = buildGlobal.Invoke(builder, null);
                if (globalSettings == null)
                {
                    return false;
                }

                var registerMethod = globalSettings.GetType().GetMethod("Register", BindingFlags.Public | BindingFlags.Instance);
                _unregisterMethod = globalSettings.GetType().GetMethod("Unregister", BindingFlags.Public | BindingFlags.Instance);
                if (registerMethod == null)
                {
                    return false;
                }

                registerMethod.Invoke(globalSettings, null);
                _registeredGlobalSettings = globalSettings;
                _logger?.Info("MCMv5 Mod Options entegrasyonu kaydedildi (" + ModIdentity.DisplayName + ").");
                return true;
            }
            catch (Exception ex)
            {
                _logger?.Warn("İsteğe bağlı MCMv5 Mod Options kaydı atlandı; yerleşik Ayarlar ekranı etkin kalır: " + ex.Message);
                return false;
            }
        }

        public void Dispose()
        {
            var settings = _registeredGlobalSettings;
            var unregister = _unregisterMethod;
            _registeredGlobalSettings = null;
            _unregisterMethod = null;

            if (settings != null && unregister != null)
            {
                try { unregister.Invoke(settings, null); } catch { }
            }
        }

        private void RegisterGeneralGroup(
            object builder,
            Assembly mcmAssembly,
            Type groupBuilderInterface,
            Type proxyRefOpenType,
            Type dropdownOpenType)
        {
            AddGroup(builder, "Genel", groupBuilderInterface, group =>
            {
                InvokeIfPresent(group, "SetGroupOrder", 0);

                AddBoolSetting(group, mcmAssembly, proxyRefOpenType, "calradia_voice_enabled", "Sesli Etkileşimi Etkinleştir",
                    "Bas-konuş (Whisper + Gemini + Piper) ses hattını açar veya kapatır.", 0,
                    () => _getConfig().VoiceEnabled,
                    val => _applyConfig(_getConfig().WithUpdates(voiceEnabled: val), false));

                AddBoolSetting(group, mcmAssembly, proxyRefOpenType, "calradia_voice_output", "Sesli Yanıt (Piper TTS)",
                    "Gemini yanıtlarını yerel Piper Türkçe sesiyle seslendirir.", 1,
                    () => _getConfig().VoiceOutputEnabled,
                    val => _applyConfig(_getConfig().WithUpdates(voiceOutputEnabled: val), false));

                AddBoolSetting(group, mcmAssembly, proxyRefOpenType, "calradia_default_context", "Varsayılan Canlı Kampanya Bağlamı",
                    "Oyun içi panelde 'Canlı kampanya bağlamını kullan' seçeneğinin varsayılan durumunu belirler.", 2,
                    () => _getConfig().DefaultUseCampaignContext,
                    val => _applyConfig(_getConfig().WithUpdates(defaultUseCampaignContext: val), false));

                var advisorModeLabels = AdvisorOverlayConfig.OrderedAdvisorRoutingLabelsTr;
                var initialAdvisorIdx = FindIndexIgnoreCase(advisorModeLabels, _getConfig().FormatAdvisorRoutingModeLabelTr());
                var advisorModeDropdown = CreateDropdown(dropdownOpenType, advisorModeLabels, initialAdvisorIdx);
                AddDropdownSetting(group, mcmAssembly, proxyRefOpenType, dropdownOpenType,
                    "calradia_advisor_mode", "Danışman Modu",
                    "Otomatik (Gemma 4 26B + Flash-Lite), yalnızca Gemma 4 26B veya yalnızca Flash-Lite seçer.", 3,
                    initialAdvisorIdx,
                    () => advisorModeDropdown,
                    dd =>
                    {
                        var selectedLabel = GetDropdownSelectedValue(dd);
                        if (!string.IsNullOrWhiteSpace(selectedLabel))
                        {
                            var canonical = AdvisorOverlayConfig.NormalizeAdvisorRoutingMode(selectedLabel);
                            _applyConfig(_getConfig().WithUpdates(advisorRoutingMode: canonical), false);
                        }
                    });

                var pttKeys = AdvisorOverlayConfig.OrderedPushToTalkKeyChoices;
                var initialPttIdx = FindIndexIgnoreCase(pttKeys, _getConfig().PushToTalkKeyName);
                var pttDropdown = CreateDropdown(dropdownOpenType, pttKeys, initialPttIdx);
                AddDropdownSetting(group, mcmAssembly, proxyRefOpenType, dropdownOpenType,
                    "calradia_ptt_key", "Bas-Konuş Tuşu",
                    "Konuşmak için basılı tutulacak tuş (varsayılan: F8). Panel tuşu (F10) ile çakışmaz.", 4,
                    initialPttIdx,
                    () => pttDropdown,
                    dd =>
                    {
                        var selected = GetDropdownSelectedValue(dd);
                        if (!string.IsNullOrWhiteSpace(selected))
                        {
                            _applyConfig(_getConfig().WithUpdates(pushToTalkKeyName: selected), false);
                        }
                    });

                AddBoolSetting(group, mcmAssembly, proxyRefOpenType, "calradia_ptt_alt", "Bas-Konuş İçin Alt Tuşu Gerekli",
                    "Etkinse bas-konuş için Alt + seçili tuş gerekir.", 5,
                    () => _getConfig().PushToTalkRequireAlt,
                    val => _applyConfig(_getConfig().WithUpdates(pushToTalkRequireAlt: val), false));

                AddBoolSetting(group, mcmAssembly, proxyRefOpenType, "calradia_ptt_ctrl", "Bas-Konuş İçin Ctrl Tuşu Gerekli",
                    "Etkinse bas-konuş için Ctrl + seçili tuş gerekir.", 6,
                    () => _getConfig().PushToTalkRequireControl,
                    val => _applyConfig(_getConfig().WithUpdates(pushToTalkRequireControl: val), false));

                AddBoolSetting(group, mcmAssembly, proxyRefOpenType, "calradia_ptt_shift", "Bas-Konuş İçin Shift Tuşu Gerekli",
                    "Etkinse bas-konuş için Shift + seçili tuş gerekir.", 7,
                    () => _getConfig().PushToTalkRequireShift,
                    val => _applyConfig(_getConfig().WithUpdates(pushToTalkRequireShift: val), false));

                AddIntegerSetting(group, mcmAssembly, proxyRefOpenType, "calradia_max_duration", "Azami Kayıt Süresi (sn)",
                    "Tuş bırakma olayı kaçırılırsa kaydı güvenle durduran üst süre sınırı.", 8,
                    AdvisorOverlayConfig.MinMaxRecordingSeconds,
                    AdvisorOverlayConfig.MaxAllowedRecordingSeconds,
                    () => _getConfig().MaxRecordingSeconds,
                    val => _applyConfig(_getConfig().WithUpdates(maxRecordingSeconds: val), false));
            });
        }

        private void RegisterMicrophoneGroup(
            object builder,
            Assembly mcmAssembly,
            Type groupBuilderInterface,
            Type proxyRefOpenType,
            Type dropdownOpenType)
        {
            AddGroup(builder, "Mikrofon", groupBuilderInterface, group =>
            {
                InvokeIfPresent(group, "SetGroupOrder", 1);

                var choices = new List<string> { "Varsayılan (settings.json)" };
                var detected = _getAvailableMicrophones();
                if (detected != null)
                {
                    for (var i = 0; i < detected.Length; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(detected[i]))
                        {
                            choices.Add(detected[i]);
                        }
                    }
                }

                var currentName = _getConfig().PreferredMicDeviceName;
                if (!string.IsNullOrWhiteSpace(currentName) &&
                    !choices.Any(c => string.Equals(c, currentName, StringComparison.OrdinalIgnoreCase)))
                {
                    choices.Add(currentName);
                }

                var selectedIdx = string.IsNullOrWhiteSpace(currentName)
                    ? 0
                    : FindIndexIgnoreCase(choices.ToArray(), currentName);

                var micDropdown = CreateDropdown(dropdownOpenType, choices.ToArray(), selectedIdx);
                AddDropdownSetting(group, mcmAssembly, proxyRefOpenType, dropdownOpenType,
                    "calradia_mic_device", "Mikrofon Aygıtı",
                    "Varsayılan seçenek yerel settings.json içindeki mikrofon dizinini korur.", 0,
                    selectedIdx,
                    () => micDropdown,
                    dd =>
                    {
                        var idx = GetDropdownSelectedIndex(dd);
                        var name = idx > 0 ? GetDropdownSelectedValue(dd) : string.Empty;
                        _applyConfig(_getConfig().WithUpdates(
                            preferredMicDeviceName: name,
                            preferredMicDeviceIndex: idx > 0 ? idx - 1 : -1), false);
                    });

                AddButtonSetting(group, mcmAssembly, proxyRefOpenType, "calradia_mic_test", "Mikrofon Testi",
                    "Test Et",
                    "Yerel mikrofon giriş düzeyini kısaca test eder. Gemini API'ye kesinlikle ses göndermez.", 1,
                    _onTestMic);
            });
        }

        private void RegisterSpeechEngineGroup(
            object builder,
            Assembly mcmAssembly,
            Type groupBuilderInterface,
            Type proxyRefOpenType)
        {
            AddGroup(builder, "Ses Motoru (Gelişmiş)", groupBuilderInterface, group =>
            {
                InvokeIfPresent(group, "SetGroupOrder", 2);

                AddTextSetting(group, mcmAssembly, proxyRefOpenType, "calradia_whisper_exe", "Whisper Uygulama Yolu",
                    "Boş bırakılırsa otomatik bulunur (whisper-cli.exe). GEMINI_API_KEY burada saklanmaz.", 0,
                    () => _getConfig().WhisperExePath,
                    val => ApplyValidatedPathUpdate(val, p => _getConfig().WithUpdates(whisperExePath: p)));

                AddTextSetting(group, mcmAssembly, proxyRefOpenType, "calradia_whisper_model", "Whisper Model Yolu",
                    "Boş bırakılırsa otomatik bulunur (ör. models/ggml-small.bin).", 1,
                    () => _getConfig().WhisperModelPath,
                    val => ApplyValidatedPathUpdate(val, p => _getConfig().WithUpdates(whisperModelPath: p)));

                AddTextSetting(group, mcmAssembly, proxyRefOpenType, "calradia_piper_exe", "Piper Uygulama Yolu",
                    "Boş bırakılırsa otomatik bulunur (piper.exe).", 2,
                    () => _getConfig().PiperExePath,
                    val => ApplyValidatedPathUpdate(val, p => _getConfig().WithUpdates(piperExePath: p)));

                AddTextSetting(group, mcmAssembly, proxyRefOpenType, "calradia_piper_voice", "Piper Ses Modeli Yolu",
                    "Boş bırakılırsa otomatik bulunur (ör. models/tr_TR-dfki-medium.onnx).", 3,
                    () => _getConfig().PiperVoicePath,
                    val => ApplyValidatedPathUpdate(val, p => _getConfig().WithUpdates(piperVoicePath: p)));

                AddButtonSetting(group, mcmAssembly, proxyRefOpenType, "calradia_refresh_deps", "Bağımlılık Denetimi",
                    "Denetle",
                    "Yerel Whisper, Piper ve mikrofon durumunu yeniden sorgular.", 4,
                    _onRefreshDependencies);

                AddButtonSetting(group, mcmAssembly, proxyRefOpenType, "calradia_reset_paths", "Teknik Yolları Sıfırla",
                    "Varsayılana Dön",
                    "Özel Whisper ve Piper dosya yollarını temizleyip otomatik algılamaya döner.", 5,
                    () => _applyConfig(_getConfig().WithResetSpeechPaths(), true));
            });
        }

        private void ApplyValidatedPathUpdate(string rawPath, Func<string, AdvisorOverlayConfig> updater)
        {
            var trimmed = rawPath == null ? string.Empty : rawPath.Trim();
            if (!AdvisorOverlayConfig.IsValidPathOverride(trimmed))
            {
                return;
            }

            _applyConfig(updater(trimmed), false);
        }

        private static void AddGroup(object builder, string groupName, Type groupBuilderInterface, Action<object> configure)
        {
            var createGroup = builder.GetType().GetMethod("CreateGroup", BindingFlags.Public | BindingFlags.Instance);
            if (createGroup == null) return;

            var actionType = typeof(Action<>).MakeGenericType(groupBuilderInterface);
            var wrapper = CreateTypedAction(actionType, configure);
            createGroup.Invoke(builder, new object[] { groupName, wrapper });
        }

        private static void AddBoolSetting(
            object group,
            Assembly mcmAssembly,
            Type proxyRefOpenType,
            string id,
            string name,
            string hint,
            int order,
            Func<bool> getter,
            Action<bool> setter)
        {
            var propBuilderType = mcmAssembly.GetType("MCM.Abstractions.FluentBuilder.Models.ISettingsPropertyBoolBuilder");
            var addMethod = group.GetType().GetMethod("AddBool", BindingFlags.Public | BindingFlags.Instance);
            if (propBuilderType == null || addMethod == null) return;

            var proxy = CreateProxyRef(proxyRefOpenType, typeof(bool), getter, setter);
            var cfg = CreatePropertyConfigAction(propBuilderType, order, hint);
            addMethod.Invoke(group, new object[] { id, name, proxy, cfg });
        }

        private static void AddIntegerSetting(
            object group,
            Assembly mcmAssembly,
            Type proxyRefOpenType,
            string id,
            string name,
            string hint,
            int order,
            int minValue,
            int maxValue,
            Func<int> getter,
            Action<int> setter)
        {
            var propBuilderType = mcmAssembly.GetType("MCM.Abstractions.FluentBuilder.Models.ISettingsPropertyIntegerBuilder");
            var addMethod = group.GetType().GetMethod("AddInteger", BindingFlags.Public | BindingFlags.Instance);
            if (propBuilderType == null || addMethod == null) return;

            var proxy = CreateProxyRef(proxyRefOpenType, typeof(int), getter, setter);
            var cfg = CreatePropertyConfigAction(propBuilderType, order, hint);
            addMethod.Invoke(group, new object[] { id, name, minValue, maxValue, proxy, cfg });
        }

        private static void AddTextSetting(
            object group,
            Assembly mcmAssembly,
            Type proxyRefOpenType,
            string id,
            string name,
            string hint,
            int order,
            Func<string> getter,
            Action<string> setter)
        {
            var propBuilderType = mcmAssembly.GetType("MCM.Abstractions.FluentBuilder.Models.ISettingsPropertyTextBuilder");
            var addMethod = group.GetType().GetMethod("AddText", BindingFlags.Public | BindingFlags.Instance);
            if (propBuilderType == null || addMethod == null) return;

            var proxy = CreateProxyRef(proxyRefOpenType, typeof(string), getter, setter);
            var cfg = CreatePropertyConfigAction(propBuilderType, order, hint);
            addMethod.Invoke(group, new object[] { id, name, proxy, cfg });
        }

        private static void AddButtonSetting(
            object group,
            Assembly mcmAssembly,
            Type proxyRefOpenType,
            string id,
            string name,
            string content,
            string hint,
            int order,
            Action onClick)
        {
            var propBuilderType = mcmAssembly.GetType("MCM.Abstractions.FluentBuilder.Models.ISettingsPropertyButtonBuilder");
            var addMethod = group.GetType().GetMethod("AddButton", BindingFlags.Public | BindingFlags.Instance);
            if (propBuilderType == null || addMethod == null) return;

            Func<Action> getter = () => onClick;
            Action<Action> setter = _ => { };
            var proxy = CreateProxyRef(proxyRefOpenType, typeof(Action), getter, setter);
            var cfg = CreatePropertyConfigAction(propBuilderType, order, hint);
            addMethod.Invoke(group, new object[] { id, name, proxy, content, cfg });
        }

        private static void AddDropdownSetting(
            object group,
            Assembly mcmAssembly,
            Type proxyRefOpenType,
            Type dropdownOpenType,
            string id,
            string name,
            string hint,
            int order,
            int selectedIndex,
            Func<object> getterObj,
            Action<object> setterObj)
        {
            var propBuilderType = mcmAssembly.GetType("MCM.Abstractions.FluentBuilder.Models.ISettingsPropertyDropdownBuilder");
            var addMethod = group.GetType().GetMethod("AddDropdown", BindingFlags.Public | BindingFlags.Instance);
            if (propBuilderType == null || addMethod == null) return;

            var closedDropdown = dropdownOpenType.MakeGenericType(typeof(string));
            var closedProxy = proxyRefOpenType.MakeGenericType(closedDropdown);
            var getterDelegate = CreateTypedFunc(typeof(Func<>).MakeGenericType(closedDropdown), getterObj);
            var setterDelegate = CreateTypedAction(typeof(Action<>).MakeGenericType(closedDropdown), setterObj);
            var proxy = Activator.CreateInstance(closedProxy, getterDelegate, setterDelegate);
            var cfg = CreatePropertyConfigAction(propBuilderType, order, hint);

            addMethod.Invoke(group, new object[] { id, name, selectedIndex, proxy, cfg });
        }

        private static object CreateDropdown(Type dropdownOpenType, string[] items, int selectedIndex)
        {
            var closed = dropdownOpenType.MakeGenericType(typeof(string));
            var safeIdx = selectedIndex < 0 || selectedIndex >= items.Length ? 0 : selectedIndex;
            return Activator.CreateInstance(closed, (IEnumerable<string>)items, safeIdx);
        }

        private static string GetDropdownSelectedValue(object dropdown)
        {
            if (dropdown == null) return string.Empty;
            var prop = dropdown.GetType().GetProperty("SelectedValue", BindingFlags.Public | BindingFlags.Instance);
            return prop?.GetValue(dropdown) as string ?? string.Empty;
        }

        private static int GetDropdownSelectedIndex(object dropdown)
        {
            if (dropdown == null) return 0;
            var prop = dropdown.GetType().GetProperty("SelectedIndex", BindingFlags.Public | BindingFlags.Instance);
            var val = prop?.GetValue(dropdown);
            return val is int i ? i : 0;
        }

        private static object CreateProxyRef<T>(Type proxyRefOpenType, Type valueType, Func<T> getter, Action<T> setter)
        {
            var closed = proxyRefOpenType.MakeGenericType(valueType);
            return Activator.CreateInstance(closed, getter, setter);
        }

        private static Delegate CreatePropertyConfigAction(Type propBuilderType, int order, string hint)
        {
            var actionType = typeof(Action<>).MakeGenericType(propBuilderType);
            return CreateTypedAction(actionType, propBuilder =>
            {
                InvokeIfPresent(propBuilder, "SetOrder", order);
                InvokeIfPresent(propBuilder, "SetRequireRestart", false);
                InvokeIfPresent(propBuilder, "SetHintText", hint);
            });
        }

        private static Delegate CreateTypedAction(Type delegateType, Action<object> callback)
        {
            var targetArg = delegateType.GetGenericArguments()[0];
            var helper = typeof(TypedActionAdapter<>).MakeGenericType(targetArg);
            var instance = Activator.CreateInstance(helper, callback);
            var invoke = helper.GetMethod("Invoke", BindingFlags.Public | BindingFlags.Instance);
            return Delegate.CreateDelegate(delegateType, instance, invoke);
        }

        private static Delegate CreateTypedFunc(Type delegateType, Func<object> callback)
        {
            var returnType = delegateType.GetGenericArguments()[0];
            var helper = typeof(TypedFuncAdapter<>).MakeGenericType(returnType);
            var instance = Activator.CreateInstance(helper, callback);
            var invoke = helper.GetMethod("Invoke", BindingFlags.Public | BindingFlags.Instance);
            return Delegate.CreateDelegate(delegateType, instance, invoke);
        }

        private static void InvokeIfPresent(object target, string methodName, params object[] args)
        {
            if (target == null) return;
            var method = target.GetType().GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance);
            if (method != null)
            {
                method.Invoke(target, args);
            }
        }

        private static int FindIndexIgnoreCase(string[] items, string value)
        {
            for (var i = 0; i < items.Length; i++)
            {
                if (string.Equals(items[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }

        private sealed class TypedActionAdapter<T>
        {
            private readonly Action<object> _callback;
            public TypedActionAdapter(Action<object> callback) { _callback = callback; }
            public void Invoke(T arg) { _callback(arg); }
        }

        private sealed class TypedFuncAdapter<T>
        {
            private readonly Func<object> _callback;
            public TypedFuncAdapter(Func<object> callback) { _callback = callback; }
            public T Invoke() { return (T)_callback(); }
        }
    }
}
