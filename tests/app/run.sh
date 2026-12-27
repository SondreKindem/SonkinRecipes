#!/bin/sh
# Starts a server with nothing in it and an emulator, and tries the app on them. Used by the build on GitHub.
#   tests/app/run.sh "system-images;android-36;google_apis;x86_64" path/to/app.apk path/to/folder-for-screenshots
set -e
image=$1 apk=$2 shots=$3
tools=$ANDROID_HOME/cmdline-tools/latest/bin
# Without this the two tools below can disagree about where phones are kept.
export ANDROID_AVD_HOME="$HOME/.android/avd"
mkdir -p "$ANDROID_AVD_HOME"
yes | "$tools/sdkmanager" emulator platform-tools "$image" > /dev/null
echo no | "$tools/avdmanager" create avd --force --name app-test --package "$image" --device pixel_6

DataPath=$(mktemp -d) SetupCode=test-code ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://0.0.0.0:8080 \
  dotnet run --no-launch-profile --project src/SonkinRecipes.Server > server.log 2>&1 &
"$ANDROID_HOME/emulator/emulator" -avd app-test -memory 4096 -cores 4 -no-window -no-audio -no-boot-anim -no-snapshot -gpu swiftshader_indirect > emulator.log 2>&1 &

export PATH="$ANDROID_HOME/platform-tools:$PATH"
timeout 300 adb wait-for-device shell 'until [ "$(getprop sys.boot_completed)" = 1 ]; do sleep 1; done' || { tail -40 emulator.log; exit 1; }
timeout 120 sh -c 'until curl -sf http://localhost:8080/healthz; do sleep 1; done'
# A phone that has just started is slow, and Android would cover the app with questions about that.
adb shell 'settings put global hide_error_dialogs 1; settings put global window_animation_scale 0; settings put global transition_animation_scale 0; settings put global animator_duration_scale 0; input keyevent 82'
# Google Play services restarts itself soon after a first start. Android then also closes every app that has got a font from it, which includes this one.
adb shell pm disable-user --user 0 com.google.android.gms
node tests/app/app.test.mjs "$apk" "$shots"
