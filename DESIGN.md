---
version: alpha
name: Jump School
description: >-
  The interface stands inside the level. Signs are planted in the ground, numbers are blocks to jump at,
  and a result is a tower that its owner stands on.
omitted:
  - section: rounded
    reason: Everything is made of square pixels.
colors:
  primary: "#CB815E"
  sky: "#DFF6F5"
  haze: "#C2E3E8"
  wood: "#CB815E"
  wood-light: "#F4AC66"
  wood-shade: "#9F5A52"
  wood-edge: "#6F3E43"
  sign-text: "#4A2529"
  ink: "#2B3044"
  white: "#FFFFFF"
  gold: "#F4B41B"
  gold-text: "#FFE478"
typography:
  name:
    fontFamily: Jersey 15
    fontSize: 240px
    lineHeight: 1
  title:
    fontFamily: Jersey 15
    fontSize: 180px
    lineHeight: 1
  sign:
    fontFamily: Jersey 15
    fontSize: 120px
    lineHeight: 1
  text:
    fontFamily: Jersey 15
    fontSize: 60px
    lineHeight: 1
spacing:
  pixel: 4px
  gap: 24px
  margin: 32px
  tile: 72px
motion:
  rise:
    duration: 140ms
    delay: 0ms
    timingFunction: cubic-bezier(0.34, 1.56, 0.64, 1)
  press:
    duration: 70ms
    delay: 0ms
    timingFunction: ease-out
components:
  big-sign:
    backgroundColor: "{colors.wood}"
    textColor: "{colors.sign-text}"
    typography: "{typography.sign}"
    height: 144px
  big-sign-selected:
    backgroundColor: "{colors.wood}"
    textColor: "{colors.white}"
    typography: "{typography.sign}"
    height: 144px
  board:
    backgroundColor: "{colors.wood}"
    textColor: "{colors.sign-text}"
    typography: "{typography.text}"
    width: 240px
    height: 72px
  board-chosen:
    backgroundColor: "{colors.gold}"
    textColor: "{colors.sign-text}"
    typography: "{typography.text}"
    width: 240px
    height: 72px
  ground:
    backgroundColor: "{colors.wood}"
    textColor: "{colors.white}"
    typography: "{typography.text}"
    height: 216px
---

# The look of Jump School

## Overview

**The interface is a level.** Six pupils practised to jump through levels, so the menu, the results and the report card
are built like one: ground to stand on, wood to read, blocks to count. Nothing lies on top of the game as a panel, a card
or a window. All parts are made from the tiles of [Pixel Platformer](https://kenney.nl/assets/pixel-platformer) by Kenney,
the same tiles as the levels.

Four ideas hold everything together:

1. **The ground.** Every page has the same strip of ground at the same height. What a page is about stands on it, and one
   line in the soil explains what is selected.
2. **The signs.** Everything that can be pressed is a wooden sign or a block. The selected one rises and its letters turn
   white, as if somebody had jumped against it from below.
3. **The characters.** Each pupil is one character everywhere: in the race, on the rope, on the report card and on the
   result. The green one is always the person who plays.
4. **The towers.** An amount is a stack of blocks and its owner stands on top. The report card and the result work the
   same way, so there is nothing new to learn.

## Colors

The colours are those of the tiles. Sky and haze stay light and calm. Wood belongs to things that can be pressed or read.
Gold is used for one thing only: this is yours or this is chosen. Nothing depends on colour alone. What is selected also rises,
and every character also has its own shape and its name.

## Typography

There is one font, Jersey 15, in four sizes: 240 for the name of the game, 180 for the title of a page, 120 for big signs and the
clock, 60 for everything else. The letters are drawn on a grid of 15 pixels. At these sizes, a pixel of a letter is exactly
as large as one, two, three or four pixels of a tile. A letter in front of the sky or a level has a dark outline, and a
letter in the soil has an outline of wood.

## Layout

- The screen is planned at 1920 × 1080. One pixel of a tile is 4 units, so all positions and sizes are steps of 4.
- The biggest thing on a page is what the page is about. There is only one.
- The way back is always the board at the top left. Boards for something else are at the top right.
- The margin to the edge of the screen is 32. In a level it is 40 for texts.
- In a level, the time is at the top left, the rope with the way to the flag at the top, and the name of the level at the top
  right. The middle stays free.

## Motion

Things move only when the player did something: a sign rises, a pressed sign gives way, the character runs to the
selected sign, a tower grows out of the ground. A sign needs 0.14 seconds, so that nobody has to wait. Clouds are the only thing that
moves alone.

## Do and don't

- Do use the prefabs in `Prefabs/Interface/Elements/`. A new page is made of them.
- Do put every text in the language table, in English and Spanish, and look at the page in both.
- Do use short words on signs, and a whole sentence only in the soil.
- Don't add panels, shadows, gradients, icons or round corners.
- Don't scale a picture to a size at which its pixels no longer fit the grid.
- Don't cover the level while somebody plays.

`Tests/EditMode/InterfaceTests.cs` checks what a computer can check: steps of 4, the font and its sizes, both languages, and the
credits.
