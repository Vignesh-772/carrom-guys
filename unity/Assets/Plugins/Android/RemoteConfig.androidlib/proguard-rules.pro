# The game's C# side calls RemoteConfigBridge by name through JNI and implements
# its Callback with an AndroidJavaProxy; nothing in Java references either, so
# keep both whole or a minified release cannot find them.
-keep class in.vickyapp.carromguys.remoteconfig.** { *; }
-keep interface in.vickyapp.carromguys.remoteconfig.** { *; }
