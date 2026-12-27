# Device smoke, proof, journeys and P0 acceptance only. Never source in store builds.
maestro_version=2.14.0
maestro_sha256=8ec4d45b57d8fe1cabac5063fba93fe8badd1b0768a01918be2c192b28b96500
ios_runtime=26.5
ios_model="iPhone 11"

case "${RUNNER_ENVIRONMENT:-}" in
  self-hosted)
    xcode_app=Xcode.app
    xcode_version=27.2
    xcode_build=27B52
    emulator_version=37.1.11
    platform_tools=37.0.1
    image_path=system-images/android-36.1/google_apis/arm64-v8a
    image_revision=4
    ;;
  github-hosted)
    xcode_app=Xcode_26.6.0.app
    xcode_version=26.6
    xcode_build=17F113
    emulator_version=37.3.10
    platform_tools=37.0.3
    image_path=system-images/android-34/google_apis/x86_64
    image_revision=14
    ;;
  *) echo "::error::Unknown device runner class." >&2; exit 1 ;;
esac

android_system_image="${image_path//\//;}"
