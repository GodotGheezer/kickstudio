# Build server

`KickStudioBuildServer.java` keeps one JVM running and calls Kick Assembler's `kickass.KickAssembler.main2` for each build, so builds skip JVM start-up. The compiled class is embedded in `KickStudio.Core` and written to the KickStudio data folder at run time.

After changing the Java source, rebuild the class (Java 8 bytecode so it runs on any Java 8+ runtime):

```
javac --release 8 -d src/KickStudio.Core/Resources src/KickStudio.Core/Resources/KickStudioBuildServer.java
```
