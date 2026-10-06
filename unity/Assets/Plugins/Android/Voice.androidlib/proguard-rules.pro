# The game's C# side calls CallAudio by name through JNI; nothing in Java
# references it, so keep it whole or a minified release cannot find it.
-keep class in.vickyapp.carromguys.voice.** { *; }
