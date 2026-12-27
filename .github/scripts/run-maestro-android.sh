#!/usr/bin/env bash
set -euo pipefail

API_PORT="${API_PORT:-5080}"
API_DIR="${API_DIR:-Mobile Application Cloud-Based Remote Management/CafeteriaRemotePlatform/Cloud/Cafeteria.Api}"
MOBILE_DIR="${MOBILE_DIR:-Mobile Application Cloud-Based Remote Management/CafeteriaRemotePlatform/Mobile/CafeteriaManager}"
ARTIFACTS_DIR="${ARTIFACTS_DIR:-maestro-results}"
ADB_SERIAL="${ADB_SERIAL:-emulator-5554}"

mkdir -p "$ARTIFACTS_DIR"

cleanup() {
  set +e
  if [[ -n "${API_PID:-}" ]]; then
    kill "$API_PID" >/dev/null 2>&1 || true
    wait "$API_PID" >/dev/null 2>&1 || true
  fi
}

diagnose() {
  set +e
  adb -s "$ADB_SERIAL" shell uiautomator dump /sdcard/window.xml >/dev/null 2>&1
  adb -s "$ADB_SERIAL" pull /sdcard/window.xml "$ARTIFACTS_DIR/ui.xml" >/dev/null 2>&1
  adb -s "$ADB_SERIAL" shell screencap -p /sdcard/screen.png >/dev/null 2>&1
  adb -s "$ADB_SERIAL" pull /sdcard/screen.png "$ARTIFACTS_DIR/screen.png" >/dev/null 2>&1
  adb -s "$ADB_SERIAL" logcat -d -t 1000 > "$ARTIFACTS_DIR/logcat.txt" 2>&1
  if [[ -n "${RUNNER_TEMP:-}" && -f "$RUNNER_TEMP/cafeteria-api.log" ]]; then
    cp "$RUNNER_TEMP/cafeteria-api.log" "$ARTIFACTS_DIR/api.log" 2>/dev/null || true
  fi
}

trap 'status=$?; if [[ "$status" -ne 0 ]]; then diagnose; fi; cleanup; exit "$status"' EXIT

if ! curl -fsS "http://127.0.0.1:${API_PORT}/health" >/dev/null 2>&1; then
  export ASPNETCORE_URLS="http://127.0.0.1:${API_PORT}"
  export Api__BaseUrl="$ASPNETCORE_URLS"
  export Jwt__UserSigningKey="${Jwt__UserSigningKey:-ci-only-smart-cafeteria-user-signing-key-min-32-bytes}"
  export Jwt__InstallationSigningKey="${Jwt__InstallationSigningKey:-ci-only-smart-cafeteria-install-signing-key-min-32}"
  export ConnectionStrings__Default="${ConnectionStrings__Default:-Host=localhost;Port=5432;Database=cafeteria_ci;Username=postgres;Password=postgres}"

  dotnet run --no-build --configuration Release --project "$API_DIR/Cafeteria.Api.csproj" --no-launch-profile > "$ARTIFACTS_DIR/api.log" 2>&1 &
  API_PID=$!

  for _ in $(seq 1 60); do
    if curl -fsS "http://127.0.0.1:${API_PORT}/health" >/dev/null; then
      break
    fi
    sleep 2
  done

  curl -fsS "http://127.0.0.1:${API_PORT}/health" >/dev/null
fi

DEBUG_APK="$MOBILE_DIR/android/app/build/outputs/apk/debug/app-debug.apk"
if [[ ! -f "$DEBUG_APK" ]]; then
  DEBUG_APK="$MOBILE_DIR/artifacts/android/app-debug.apk"
fi

adb -s "$ADB_SERIAL" reverse --remove-all || true
adb -s "$ADB_SERIAL" reverse "tcp:${API_PORT}" "tcp:${API_PORT}"
adb -s "$ADB_SERIAL" install -r "$DEBUG_APK"

run_flows() {
  maestro test .maestro/flows \
    --env "API_BASE_URL=http://127.0.0.1:${API_PORT}" \
    --env "E2E_EMAIL=${E2E_EMAIL:-maestro+ci@example.test}" \
    --env "E2E_PASSWORD=${E2E_PASSWORD:-Maestro!Pass123}" \
    --env "E2E_FULL_NAME=Maestro CI" \
    --env "INSTALLATION_ID=${INSTALLATION_ID:-}" \
    --format junit \
    --output "$ARTIFACTS_DIR/report.xml" \
    --debug-output "$ARTIFACTS_DIR/debug"
}

if ! run_flows; then
  diagnose
  echo "Maestro suite failed; retrying once after emulator warmup"
  adb -s "$ADB_SERIAL" shell am force-stop com.smartcafeteria.manager || true
  sleep 3
  run_flows
fi
