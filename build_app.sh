#!/bin/bash
# Build LazyScout.app — 编译 → 图标 → 拷贝资源 → 签名 → 校验 → 自检 → 打包
#
# 用法：./build_app.sh [选项]
#   --universal     同时编译 arm64 与 x86_64，并用 lipo 合并为 Universal Binary
#   --zip           签名后导出 dist/LazyScout-<version>.zip 及 .sha256 校验文件
#   --rebuild-icon  重新运行 make_icon.swift 生成图标到 assets/AppIcon.icns
#   --no-check      跳过离屏启动自检
#   -h, --help      显示本帮助
set -euo pipefail
cd "$(dirname "$0")"

usage() {
  sed -n '2,9p' "$0" | sed 's/^# \{0,1\}//'
}

APP_NAME="LazyScout"
APP="build/${APP_NAME}.app"
SDK="$(xcrun --sdk macosx --show-sdk-path)"
HOST_ARCH="$(uname -m)"
ICON="assets/AppIcon.icns"
CHECK=1
UNIVERSAL=0
MAKE_ZIP=0
REBUILD_ICON=0

for arg in "$@"; do
  case "$arg" in
    --no-check) CHECK=0 ;;
    --universal) UNIVERSAL=1 ;;
    --zip) MAKE_ZIP=1 ;;
    --rebuild-icon) REBUILD_ICON=1 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "unknown arg: $arg" >&2; exit 2 ;;
  esac
done

VERSION="$(plutil -extract CFBundleShortVersionString raw Info.plist 2>/dev/null \
  || /usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)"
if [ -z "$VERSION" ]; then
  echo "错误：无法从 Info.plist 读取 CFBundleShortVersionString" >&2
  exit 1
fi

mkdir -p build

# 默认直接使用仓库内置图标 assets/AppIcon.icns；
# 仅在图标缺失或显式传入 --rebuild-icon 时用原生 Swift 重绘（零外部依赖）。
if [ "$REBUILD_ICON" = "1" ] || [ ! -s "$ICON" ]; then
  echo "==> 生成图标"
  swift make_icon.swift
fi

if [ ! -s "$ICON" ]; then
  echo "错误：图标文件缺失或为空：$ICON" >&2
  exit 1
fi

echo "==> 编译"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

compile_binary() {
  local arch="$1"
  local out="$2"
  swiftc -O -swift-version 5 -target "${arch}-apple-macosx14.0" -sdk "$SDK" \
    -module-cache-path "/tmp/lazyscout-mc-${arch}" \
    -sdk-module-cache-path "/tmp/lazyscout-sdk-mc-${arch}" \
    main.swift \
    -o "$out" \
    -framework Cocoa -framework WebKit -framework AVFoundation -framework Carbon -framework UniformTypeIdentifiers -framework ScreenCaptureKit
}

BIN="$APP/Contents/MacOS/${APP_NAME}"
if [ "$UNIVERSAL" = "1" ]; then
  echo "    通用二进制：arm64 + x86_64"
  TMP_DIR="$(mktemp -d /tmp/lazyscout-build.XXXXXX)"
  trap 'rm -rf "$TMP_DIR"' EXIT
  compile_binary arm64 "$TMP_DIR/${APP_NAME}-arm64"
  compile_binary x86_64 "$TMP_DIR/${APP_NAME}-x86_64"
  lipo -create "$TMP_DIR/${APP_NAME}-arm64" "$TMP_DIR/${APP_NAME}-x86_64" -output "$BIN"
  chmod +x "$BIN"
  lipo -info "$BIN"
else
  echo "    本机架构：${HOST_ARCH}"
  compile_binary "$HOST_ARCH" "$BIN"
fi

echo "==> 拷贝资源"
cp start.html "$APP/Contents/Resources/start.html"
cp novel.html "$APP/Contents/Resources/novel.html"
cp Info.plist "$APP/Contents/Info.plist"
cp "$ICON" "$APP/Contents/Resources/AppIcon.icns"

# macOS 原生本地化应用名：英文系统显示 LazyScout，中文系统显示 摸鱼播放器
mkdir -p "$APP/Contents/Resources/zh-Hans.lproj" "$APP/Contents/Resources/en.lproj"
cat > "$APP/Contents/Resources/zh-Hans.lproj/InfoPlist.strings" <<'EOF'
CFBundleDisplayName = "摸鱼播放器";
CFBundleName = "摸鱼播放器";
EOF
cat > "$APP/Contents/Resources/en.lproj/InfoPlist.strings" <<'EOF'
CFBundleDisplayName = "LazyScout";
CFBundleName = "LazyScout";
EOF

echo "==> 签名"
xattr -cr "$APP"
codesign --force --deep --sign - "$APP"
codesign --verify --deep --strict --verbose=2 "$APP"
echo "签名校验通过"

if [ "$CHECK" = "1" ]; then
  echo "==> 自检（离屏窗口 + 首页快照）"
  SNAP="/tmp/lazyscout-selftest.png"
  REPORT="/tmp/lazyscout-selftest.json"
  LOG="/tmp/lazyscout-selftest.log"
  rm -f "$SNAP" "$REPORT" "$LOG"
  STEALTH_SELFTEST=1 STEALTH_SELFTEST_SNAPSHOT="$SNAP" STEALTH_SELFTEST_REPORT="$REPORT" \
    "$APP/Contents/MacOS/${APP_NAME}" >"$LOG" 2>&1 &
  PID=$!
  for _ in $(seq 1 60); do
    if [ -f "$REPORT" ]; then break; fi
    if ! kill -0 "$PID" 2>/dev/null; then break; fi
    sleep 0.5
  done
  if ! wait "$PID"; then
    echo "自检失败"
    cat "$LOG" || true
    exit 1
  fi
  if [ ! -f "$REPORT" ]; then
    echo "自检失败：未生成报告"
    cat "$LOG" || true
    exit 1
  fi
  SIZE=$(stat -f%z "$SNAP" 2>/dev/null || echo 0)
  if [ "$SIZE" -lt 3000 ]; then
    echo "自检失败：快照过小（${SIZE} 字节）"
    cat "$LOG" || true
    exit 1
  fi
  echo "自检通过：${SNAP}（${SIZE} 字节）"
  echo "        报告：${REPORT}"
fi

if [ "$MAKE_ZIP" = "1" ]; then
  echo "==> 打包发布压缩包（v${VERSION}）"
  mkdir -p dist
  ZIP="dist/LazyScout-${VERSION}.zip"
  rm -f "$ZIP" "${ZIP}.sha256"
  ditto -c -k --keepParent "$APP" "$ZIP"
  ( cd dist && shasum -a 256 "$(basename "$ZIP")" > "$(basename "$ZIP").sha256" )
  echo "发布包：$PWD/$ZIP"
  echo "校验和：$PWD/${ZIP}.sha256"
fi

echo "已打包并签名：$PWD/$APP"
