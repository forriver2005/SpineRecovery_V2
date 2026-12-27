using UnityEngine;

namespace SpineRecovery.App
{
    /// <summary>Applies the intended orientation for the mobile app and its training scenes.</summary>
    public static class ScreenOrientationService
    {
        public static void SetAppShell(bool skipFeedback)
        {
            if (skipFeedback) SetLandscape();
            else SetPortrait();
        }

        public static void SetPortrait()
        {
            Screen.autorotateToPortrait = true;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = false;
            Screen.autorotateToLandscapeRight = false;
            Screen.orientation = ScreenOrientation.Portrait;
        }

        public static void SetLandscape()
        {
            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = false;
            Screen.orientation = ScreenOrientation.LandscapeLeft;
        }
    }
}
