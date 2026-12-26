# dmgbuild settings: the window with the app on the left and the Applications folder on the right.
files = ["build/Lidproof.app"]
symlinks = {"Applications": "/Applications"}
icon = "build/Lidproof.app/Contents/Resources/Lidproof.icns"
icon_locations = {"Lidproof.app": (170, 190), "Applications": (490, 190)}
background = "dmg-background.png"  # dmgbuild also picks up dmg-background@2x.png
window_rect = ((200, 200), (660, 440))
icon_size = 116
text_size = 13
format = "ULFO"
