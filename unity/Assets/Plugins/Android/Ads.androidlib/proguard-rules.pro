# The game's C# side calls AdsBridge by name through JNI and implements its
# Callback with an AndroidJavaProxy; nothing in Java references either, so keep
# both whole or a minified release cannot find them. The Google Mobile Ads and
# UMP libraries bring their own keep rules in their AARs.
-keep class in.vickyapp.carromguys.ads.** { *; }
-keep interface in.vickyapp.carromguys.ads.** { *; }
