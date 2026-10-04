# The game's C# side calls PlayGamesBridge by name through JNI and implements
# its Callback with an AndroidJavaProxy; nothing in Java references either, so
# keep both whole or a minified release cannot find them.
-keep class in.vickyapp.carromguys.playgames.** { *; }
-keep interface in.vickyapp.carromguys.playgames.** { *; }
