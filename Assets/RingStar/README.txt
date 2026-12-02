Ring Star (圆环 C · 星轨光环) - Unity package
=============================================
1. Tools > Ring Star > Build Prefab + Demo Scene
2. Open Assets/RingStar/Scenes/RingStar_Demo.unity and press Play.

Design space 844x390 px, 1 px = 0.01 unit, orthographic camera size 1.95.
Every animated sprite carries a CssTrack that replays the board's CSS keyframes
(period / delay / timing function / opacity, offset and scale keys). Track data: Scripts/StarTimeline.cs.
Time source: DesignSpace.Now (Time.timeSinceLevelLoad). Swap it for the music clock to sync with audio.
