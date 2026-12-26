# Source this from Git Bash before any build:  source "/f/old player/env.sh"
# Keeps every cache and temp file on F: and changes nothing system-wide.
# The checkout this file is in, so a second worktree builds itself and not the first one.
export OP_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# No spaces allowed here: the NDK and FFmpeg build scripts break on them.
export OP_TOOLS="/f/oldplayer-tools"
OP_TOOLS_W="F:/oldplayer-tools"

export TEMP="$OP_TOOLS_W/tmp" TMP="$OP_TOOLS_W/tmp" TMPDIR="$OP_TOOLS/tmp"

# .NET
export DOTNET_ROOT="$OP_TOOLS_W/dotnet"
export DOTNET_CLI_HOME="$OP_TOOLS_W/dotnet-home"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_MULTILEVEL_LOOKUP=0
export NUGET_PACKAGES="$OP_TOOLS_W/nuget"
export NUGET_HTTP_CACHE_PATH="$OP_TOOLS_W/nuget-http"

# Android: the SDK and Gradle are shared with other projects, so treat them as read-only.
export ANDROID_HOME="F:/android/sdk"
export ANDROID_USER_HOME="$OP_TOOLS_W/android-user"
export ANDROID_AVD_HOME="$OP_TOOLS_W/android-user/avd"
export GRADLE_USER_HOME="$OP_TOOLS_W/gradle-home"
export OP_NDK="$OP_TOOLS/ndk"

export PATH="$OP_TOOLS/dotnet:$OP_TOOLS/cmake/bin:/f/android/gradle/gradle-9.6.1/bin:/f/android/sdk/platform-tools:$PATH"
