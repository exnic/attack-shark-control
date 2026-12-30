#!/bin/sh
# Builds dist/attack-shark-control-<version>-linux-x64.tar.gz and the .deb. Needs the .NET 8 SDK and dpkg-deb.
set -e
cd "$(dirname "$0")"
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' attack-shark-control.csproj)
name=attack-shark-control
out="${OUT:-$PWD/dist}"; work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
mkdir -p "$out"
dotnet publish $name.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o "$work/bin" --nologo -v quiet
top="$work/$name-$version"; mkdir "$top"
install -m755 "$work/bin/$name" "$top/$name"
install -m644 packaging/$name.desktop packaging/$name.png packaging/60-$name.rules ../LICENSE "$top/"
install -m755 packaging/install.sh "$top/"
tar -C "$work" --owner=0 --group=0 -czf "$out/$name-$version-linux-x64.tar.gz" "$name-$version"
deb="$work/deb"
install -Dm755 "$top/$name" "$deb/usr/bin/$name"
install -Dm644 packaging/$name.desktop "$deb/usr/share/applications/$name.desktop"
install -Dm644 packaging/$name.png "$deb/usr/share/icons/hicolor/256x256/apps/$name.png"
install -Dm644 packaging/60-$name.rules "$deb/usr/lib/udev/rules.d/60-$name.rules"
install -Dm644 ../LICENSE "$deb/usr/share/doc/$name/copyright"
mkdir "$deb/DEBIAN"
cat > "$deb/DEBIAN/control" <<CONTROL
Package: $name
Version: $version
Architecture: amd64
Maintainer: exnic <131549713+exnic@users.noreply.github.com>
Depends: libc6, libgcc-s1, libstdc++6, libfontconfig1, libx11-6, libice6, libsm6, udev
Section: utils
Priority: optional
Homepage: https://github.com/exnic/attack-shark-control
Description: Unofficial settings app for Attack Shark mice
 Buttons, DPI stages, polling rate, debounce, lift-off distance and sleep.
CONTROL
cat > "$deb/DEBIAN/postinst" <<'POST'
#!/bin/sh
set -e
if [ "$1" = configure ] && [ -d /run/udev ]; then
  udevadm control --reload-rules || true
  modprobe uinput 2>/dev/null || true
  udevadm trigger --action=change --subsystem-match=hidraw --subsystem-match=input --subsystem-match=misc || true
fi
POST
chmod 755 "$deb/DEBIAN/postinst"
dpkg-deb --root-owner-group --build "$deb" "$out/${name}_${version}_amd64.deb" >/dev/null
ls -l "$out"
