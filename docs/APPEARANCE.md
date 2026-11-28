# Appearance themes

Open **Manager settings → Appearance**. Apply **Default**, **Tanya Degurechaff**, **C.C.**, **Zero Two**, or **Kurei Kei**. The original light/dark switch remains available in Default. From an anime edition, the switch returns to the previous Default light/dark setting.

The edition and appearance options persist in browser storage for this manager address, across refreshes and backend restarts. Another browser, port, or address has its own preferences. **Reset theme preferences** restores the original dark appearance and all option defaults.

Tanya uses squared command controls and brass grid details. C.C. pairs serif headings with gold-edged controls and restrained checkerboard motifs. Zero Two uses asymmetric technical accents and segmented progress bars. Kurei Kei uses bright glass capsules and rounded sky-blue controls. Shared panel widths and navigation are the same across all editions.

## Character artwork and overrides

The anime editions use CSS backgrounds and translucent panels. The Tanya, Zero Two and Kurei Kei portraits were generated with OpenAI image generation, using the supplied Faceless Anime Vector Art 1.0 specification and separate official character references. The existing C.C. illustration was the quality benchmark. Tanya directs with a field folio under one arm, Zero Two pivots mid-step, and Kurei Kei waves with a tablet. The portraits were redrawn with fewer hair divisions, broader cel shadows and simpler uniform details while keeping those gestures. The portraits and their separate card previews are transparent WebP files in a vector-like style. C.C.’s original bundled illustration is preserved. Character art sits behind the interface and keeps the same panel widths as Default. The image slots support separate backdrop, character and preview overrides. The preceding artwork is recoverable from the local Git archive branch `codex/anime-artwork-archive` at `f861a74`.

Under the manager's configured data directory, add a `themes` folder and the matching edition subdirectory.

| Edition | Subdirectory | Bundled character artwork |
| --- | --- | --- |
| Tanya Degurechaff | `tanya` | Generated. Identity reference: [official character art](https://youjo-senki.jp/tv/character/?chr=1) |
| C.C. | `cc` | [C.C. wallpaper from Doki Theme, cropped to the figure](https://github.com/doki-theme/doki-theme-assets/blob/master/syncedAssets.json#L1672) |
| Zero Two | `zero-two` | Generated. Identity reference: [official character art](https://darli-fra.jp/character/) |
| Kurei Kei | `kurei-kei` | Generated. Identity references: [Ixy’s layered standing illustration](https://pronama.jp/2018/07/03/tachie/) and the supplied CrystalDiskInfo Kurei Kei screenshot |

To override the bundled artwork, save your files using these names. Use WebP, AVIF, or PNG. If more than one format exists for an asset, the manager prefers them in that order. Each file may be up to 8 MiB.

- `character.webp` for the large side illustration. A transparent portrait is ideal.
- `background.webp` for the full-window background. A wide landscape with the focal point toward the character side works best.
- `thumbnail.webp` for the preview card. If absent, the card uses the background or the built-in pattern. The character is composited over it.

Reload the manager page after adding files. The supplied artwork appears on the sign-in screen for browsers using the edition, so the artwork files are accessible without signing in. The normal manager network restrictions still apply.

Additional sources include the [Doki Visual Studio releases](https://github.com/doki-theme/doki-theme-visualstudio/releases) and the [Pronama download library](https://kei.pronama.jp/download/). The generated portraits are derivative depictions of third-party characters. Character rights remain with their respective owners. Pronama describes reuse terms separately in its [illustration guidelines](https://kei.pronama.jp/guideline-others/).
