#!/bin/sh
# Installs Attack Shark Control for all users. "./install.sh --remove" takes it out again.
set -e
case "$1" in ""|--remove) ;; *) echo "Usage: ./install.sh [--remove]" >&2; exit 2;; esac
cd "$(dirname "$0")"
[ "$(id -u)" = 0 ] || exec sudo sh ./install.sh "$@"
rules=/etc/udev/rules.d/60-attack-shark-control.rules
if [ "$1" = --remove ]; then
  rm -f /usr/local/bin/attack-shark-control /usr/local/share/applications/attack-shark-control.desktop /usr/local/share/icons/hicolor/256x256/apps/attack-shark-control.png "$rules"
  udevadm control --reload-rules
  echo "Removed. Your settings files stay in ~/.config/attack-shark-control."
  exit 0
fi
install -Dm755 attack-shark-control /usr/local/bin/attack-shark-control
install -Dm644 attack-shark-control.desktop /usr/local/share/applications/attack-shark-control.desktop
install -Dm644 attack-shark-control.png /usr/local/share/icons/hicolor/256x256/apps/attack-shark-control.png
install -Dm644 60-attack-shark-control.rules "$rules"
udevadm control --reload-rules
modprobe uinput 2>/dev/null || true
udevadm trigger --action=change --subsystem-match=hidraw --subsystem-match=input --subsystem-match=misc || true
echo "Installed. Start \"Attack Shark Control\" from the applications menu."
echo "If the mouse is not found, unplug its receiver and plug it back in."
