using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Gives interactive desktop players a predictable full-viewport presentation.
    /// Unity command-line screen options remain authoritative for automated builds.
    /// </summary>
    public static class DisplayBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        static void ConfigureDisplay()
        {
            if (Application.isBatchMode || HasCommandLineScreenOverride())
                return;

#if UNITY_STANDALONE_OSX || UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX
            Display display = Display.main;
            int width = Mathf.Max(1280, display.systemWidth);
            int height = Mathf.Max(720, display.systemHeight);
            Screen.SetResolution(width, height, FullScreenMode.FullScreenWindow);
#endif
        }

        static bool HasCommandLineScreenOverride()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.Equals("-screen-fullscreen", StringComparison.OrdinalIgnoreCase) ||
                    arg.Equals("-screen-width", StringComparison.OrdinalIgnoreCase) ||
                    arg.Equals("-screen-height", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
