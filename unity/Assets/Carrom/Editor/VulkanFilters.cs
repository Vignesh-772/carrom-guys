// Which Android phones are kept off Vulkan. Vulkan stays the first API, and
// GLES3 is listed after it, so a phone denied here runs on GLES3, which URP
// draws the whole game with. The phones denied are the ones whose Vulkan
// drivers are the likeliest cause of a white, black or garbled screen in
// URP games: anything on Android 9 or older (drivers of that age pass the
// engine's own minimum version checks and still misbehave), Mali Midgard
// (T-series) and the first Bifrost GPUs (G71, G72), and PowerVR GE8xxx. A
// device log from a phone that showed white names its GPU; deny exactly that
// here once it is known.
//
// Unity 6 keeps these in a Vulkan Device Filtering Asset, assigned in the
// Player settings (the older allow/deny lists are obsolete). The asset is
// written from this table at every Android build (BuildScript.Configure), so
// the table is the only place they are decided.
using System;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Carrom.Editor
{
    public static class VulkanFilters
    {
        public const string AssetPath = "Assets/Settings/VulkanDeviceFilters.asset";

        /// <summary>
        /// One deny rule: every field given must match. Regular expressions (ECMAScript), each
        /// written to match the whole string: the docs do not say whether the engine searches
        /// or matches, and a whole-string pattern means the same either way.
        /// </summary>
        public readonly struct Rule
        {
            public readonly string Why, DeviceName, AndroidOsVersion;

            public Rule(string why, string deviceName = null, string androidOsVersion = null)
            {
                Why = why;
                DeviceName = deviceName;
                AndroidOsVersion = androidOsVersion;
            }
        }

        /// <summary>The phones kept on GLES3.</summary>
        public static readonly Rule[] Deny =
        {
            // Android's version as the OS reports it: "9", "8.1.0". 10 and later have two digits.
            new Rule("Android 9 and older ship Vulkan drivers from before the fixes URP relies on", androidOsVersion: @"^[1-9](\..*)?$"),
            new Rule("Mali Midgard (T-series): Vulkan 1.0 drivers", deviceName: @"^Mali-T.*$"),
            new Rule("the first Bifrost Malis: driver bugs in early Vulkan releases", deviceName: @"^Mali-G7[12]([^0-9].*)?$"),
            new Rule("PowerVR GE8xxx (budget phones): unreliable Vulkan drivers", deviceName: @"^PowerVR Rogue GE8.*$"),
        };

        /// <summary>
        /// A phone of GPU <paramref name="deviceName"/> on Android <paramref name="androidOsVersion"/>
        /// runs on GLES3: some rule matches it (the engine's matching, re-stated for tests).
        /// </summary>
        public static bool Denied(string deviceName, string androidOsVersion)
        {
            foreach (var rule in Deny)
            {
                if (rule.DeviceName != null && !Regex.IsMatch(deviceName ?? "", rule.DeviceName, RegexOptions.ECMAScript)) continue;
                if (rule.AndroidOsVersion != null && !Regex.IsMatch(androidOsVersion ?? "", rule.AndroidOsVersion, RegexOptions.ECMAScript)) continue;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Write the filter asset from <see cref="Deny"/>, assign it in the Player settings and
        /// keep GLES3 after Vulkan (a denied phone has nothing else to run on). Android builds.
        /// </summary>
        public static void Apply()
        {
            var deny = new VulkanDeviceFilterData[Deny.Length];
            for (int i = 0; i < Deny.Length; i++)
                deny[i] = new VulkanDeviceFilterData { deviceName = Deny[i].DeviceName, androidOsVersionString = Deny[i].AndroidOsVersion };
            var lists = AssetDatabase.LoadAssetAtPath<VulkanDeviceFilterLists>(AssetPath);
            if (lists == null)
            {
                lists = new VulkanDeviceFilterLists("VulkanDeviceFilters");
                AssetDatabase.CreateAsset(lists, AssetPath);
            }
            lists.vulkanDeviceDenyFilters = deny;
            lists.vulkanDeviceAllowFilters = Array.Empty<VulkanDeviceFilterData>();
            // A bad expression fails the build here rather than on a phone.
            lists.EnsureValidOrThrow();
            EditorUtility.SetDirty(lists);
            AssetDatabase.SaveAssets();
            PlayerSettings.Android.androidVulkanDeviceFilterListAsset = lists;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
            Debug.Log($"[carrom-build] Vulkan denied on {Deny.Length} kinds of phone; they run on GLES3 ({AssetPath})");
        }
    }
}
