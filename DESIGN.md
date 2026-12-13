---
name: DocuPulse Reading Room
description: Calm warm-stone daily reading and grounded Q&A workbench for local PDF and Markdown knowledge bases.
colors:
  slate-ink: "#22303c"
  slate-ink-deep: "#16212b"
  slate-secondary: "#4c5a66"
  slate-muted: "#5a6772"
  warm-stone-canvas: "#f6f5f1"
  warm-stone-rail: "#efede6"
  warm-stone-hover: "#e8e5dc"
  warm-stone-turn: "#e9e6dd"
  paper-sheet: "#ffffff"
  hairline-subtle: "#e5e2d9"
  hairline-strong: "#d4d0c5"
  leaf-citation: "#2d6a4f"
  leaf-citation-hover: "#245540"
  leaf-citation-soft: "#eaf3ee"
  leaf-citation-border: "#c5dfd0"
  leaf-citation-muted: "#2d5a46"
  crimson-refusal: "#9b2c2c"
  crimson-refusal-soft: "#fcf3f3"
  crimson-refusal-border: "#ecc8c8"
  ochre-cache: "#8c5a18"
  ochre-cache-soft: "#fbf5ea"
  ochre-cache-border: "#e9d5b3"
typography:
  headline:
    fontFamily: "Source Sans 3, -apple-system, BlinkMacSystemFont, Segoe UI, sans-serif"
    fontSize: "1.5rem"
    fontWeight: 600
    lineHeight: 1.25
    letterSpacing: "-0.02em"
  title:
    fontFamily: "Source Sans 3, -apple-system, BlinkMacSystemFont, Segoe UI, sans-serif"
    fontSize: "1rem"
    fontWeight: 600
    lineHeight: 1.25
    letterSpacing: "-0.015em"
  body:
    fontFamily: "Source Sans 3, -apple-system, BlinkMacSystemFont, Segoe UI, sans-serif"
    fontSize: "1rem"
    fontWeight: 400
    lineHeight: 1.68
  label:
    fontFamily: "Source Sans 3, -apple-system, BlinkMacSystemFont, Segoe UI, sans-serif"
    fontSize: "0.75rem"
    fontWeight: 600
    lineHeight: 1.4
  data:
    fontFamily: "JetBrains Mono, Cascadia Code, Consolas, monospace"
    fontSize: "0.75rem"
    fontWeight: 400
    lineHeight: 1.5
    fontFeature: "tnum"
rounded:
  control: "8px"
  sheet: "12px"
  pill: "999px"
spacing:
  xs: "6px"
  sm: "10px"
  md: "16px"
  lg: "24px"
  xl: "36px"
components:
  button-primary:
    backgroundColor: "{colors.slate-ink}"
    textColor: "{colors.paper-sheet}"
    rounded: "{rounded.control}"
    padding: "6px 11px"
  button-primary-hover:
    backgroundColor: "{colors.slate-ink-deep}"
  button-quiet:
    backgroundColor: "{colors.paper-sheet}"
    textColor: "{colors.slate-ink}"
    rounded: "{rounded.control}"
    padding: "6px 11px"
  button-quiet-hover:
    backgroundColor: "{colors.warm-stone-rail}"
  source-chip:
    backgroundColor: "{colors.warm-stone-canvas}"
    textColor: "{colors.slate-ink}"
    rounded: "{rounded.pill}"
    padding: "4px 10px"
  source-chip-active:
    backgroundColor: "{colors.leaf-citation-soft}"
    textColor: "{colors.leaf-citation}"
  answer-sheet:
    backgroundColor: "{colors.paper-sheet}"
    textColor: "{colors.slate-ink}"
    rounded: "{rounded.sheet}"
    padding: "22px 26px 18px 26px"
  composer:
    backgroundColor: "{colors.paper-sheet}"
    textColor: "{colors.slate-ink}"
    rounded: "{rounded.sheet}"
    padding: "12px 14px 10px 14px"
---

# Design System: DocuPulse Reading Room

## Overview

**Creative North Star: "Sakin Okuma Odası (The Quiet Reading Room)"**

DocuPulse is a calm, daytime-first study and document Q&A workbench designed for reading long grounded answers without telemetry fatigue. Warm stone paper tones separate the persistent library rail from the centered reading stream, while crisp white sheets frame streamed assistant responses and the writing composer.

Engineering telemetry—Hybrid RRF/Cosine/FTS scores, token counts, Cache HIT/MISS diagnostics, Aspire links, and optional API keys—remains one click away behind progressive disclosure (`Teknik detaylar` and the `Teknik Müfettiş` slide-over drawer) so the default workspace stays serene and immediately usable.

**Key Characteristics:**
- Warm stone paper canvas paired with pure white reading sheets and hairline stone borders.
- Collapsible left Library Rail (`280px`) with inline drag-and-drop upload and borderless document rows.
- Centered `68ch` reading measure with clickable leaf-green citation chips that expand inline.
- Clear, honest semantic boundaries: leaf green for grounded citations, muted crimson for evidence-absent refusals, and warm ochre for semantic cache or duplicate SHA-256 notices.

## Colors

A restrained paper-and-ink palette where neutral stone layers do the structural work and saturated accents appear only to signal provenance, cache hits, or refusal boundaries.

### Primary
- **Deep Slate Ink** (`slate-ink`): Primary reading prose, brand mark, and solid primary action buttons.
- **Leaf Citation Green** (`leaf-citation`): Grounded citation pills, active document scope, keyboard focus outlines, and text caret.

### Secondary
- **Warm Ochre** (`ochre-cache`): Semantic cache hits (`Önbellekten`) and idempotent duplicate-upload notices.
- **Muted Crimson** (`crimson-refusal`): Evidence-absent refusal banners, destructive delete confirmations, and error notices.

### Neutral
- **Warm Stone Canvas** (`warm-stone-canvas`): Primary Reading Room background for comfortable daytime reading.
- **Warm Stone Rail** (`warm-stone-rail`): Secondary neutral layer for the collapsible left document library.
- **Paper Sheet** (`paper-sheet`): Elevated reading surfaces for assistant answers, the grounded composer, and the slide-over inspector drawer.
- **Stone Hairlines** (`hairline-subtle`, `hairline-strong`): Quiet structural dividers that separate surfaces without heavy shadows.
- **Slate Secondary & Muted** (`slate-secondary`, `slate-muted`): Supporting descriptions and metadata calibrated to pass WCAG AA contrast across every stone surface.

### Named Rules
**The Provenance Color Rule.** Accent colors never decorate chrome. Leaf green belongs exclusively to grounded sources and active scope, crimson to refusals and errors, and warm ochre to cache or duplicate state.
**The Tinted-Metadata Rule.** Secondary text resting on a tinted surface (such as metadata inside an active green-tinted document row) shifts to a dark shade of that surface's hue (`leaf-citation-muted`) rather than neutral gray.

## Typography

**Body & UI Font:** `Source Sans 3` (with `-apple-system, BlinkMacSystemFont, Segoe UI, sans-serif` fallback)
**Data & Code Font:** `JetBrains Mono` (with `Cascadia Code, Consolas, monospace` fallback)

**Character:** A single humanist workhorse sans carries headings, prose, labels, and controls with clean Turkish diacritic clarity (`ğ, ş, ı, İ, ö, ü, ç`), while monospace is reserved strictly for code spans, byte sizes, latency, scores, and Trace IDs using `tabular-nums`.

### Hierarchy
- **Headline** (weight 600, `1.5rem`, line-height `1.25`, tracking `-0.02em`, `text-wrap: balance`): Empty-room opening prompt ("Belgelerine sor.").
- **Title** (weight 600, `1rem`, line-height `1.25`, tracking `-0.015em`): Brand wordmark and inspector drawer title.
- **Body** (weight 400, `1rem`, line-height `1.68`, max measure `68ch`): Streamed RAG answers and user questions.
- **Label** (weight 600, `0.75rem`, line-height `1.4`): Section headings (`Kütüphane`, `Kaynaklar`), form labels, and compact controls.
- **Data** (`JetBrains Mono`, `0.75rem`, `font-variant-numeric: tabular-nums`): File sizes, durations, Cosine/FTS/RRF scores, token counts, and copyable Trace IDs.

### Named Rules
**The Data-Only Mono Rule.** Monospace never acts as a decorative "tech" label; it renders only measurements, identifiers, scores, and inline code.

## Layout

Two-region application shell filling `100vh`:
- **Left Library Rail (`280px`):** Collapsible on desktop (`display: none` when collapsed), transitioning smoothly off-canvas via `transform` on narrow viewports (`<= 860px`) with `visibility: hidden` and `inert` sync when closed.
- **Main Reading Room (`flex: 1`):** Quiet `54px` header (rail toggle, active scope pill, persistent status dot, `Yeni sohbet`, `Teknik Müfettiş`), scrollable centered `68ch` stream, and bottom sticky writing composer.
- **Slide-Over Technical Inspector (`min(440px, 100vw)`):** Off-canvas right drawer housing Top-K, tag filter, direct LLM-free Hybrid Search (`POST /api/search`), `/health` breakdown, Aspire Dashboard link, and optional `X-Api-Key`.

## Elevation & Depth

Tonal layering and `1px` stone hairlines define hierarchy at rest; shadows are omitted from resting cards and reserved strictly for floating overlays that break out of the page plane.

### Shadow Vocabulary
- **Overlay Drawer** (`box-shadow: -8px 0 28px rgba(34, 48, 60, 0.08)`): Applied only to the open `Teknik Müfettiş` slide-over drawer.
- **Toast Notification** (`box-shadow: 0 8px 24px rgba(34, 48, 60, 0.14)`): Applied only to transient feedback toasts.

### Named Rules
**The Single-Boundary Rule.** Never pair a border with a drop shadow on the same resting container. Reading sheets and inputs use `1px` borders; overlays use shadows.

## Shapes

- **Controls & inputs (`8px` radius):** Buttons, text inputs, inline upload zone, and document rows.
- **Reading sheets & composer (`12px` radius):** Assistant response cards, user turn bubbles, and the bottom writing composer.
- **Pills (`999px` radius):** Interactive source chips, active document scope badges, and semantic cache tags.
- **Browser Surfaces:** Custom text selection (`#d6e8de`), leaf-green text caret, thin warm-stone scrollbars, `2px` leaf-green `:focus-visible` outlines, and `3px` link underline offset.

## Components

### Buttons
- **Shape:** Gently curved control corners (`8px` radius).
- **Primary:** Solid `slate-ink` fill with `paper-sheet` text, darkening to `slate-ink-deep` on hover.
- **Quiet / Secondary:** `paper-sheet` fill with `1px` `hairline-strong` border, shifting to `warm-stone-rail` on hover.
- **Ghost / Icon:** Transparent resting state, tinted with `warm-stone-hover` on hover.

### Document Rows
- Borderless rows inside the warm-stone rail showing file name, format, chunk count, and byte size.
- Clicking a row scopes queries to that document (leaf-green indicator dot + `leaf-citation-soft` fill).
- Delete action reveals inline two-step confirmation (`Silinsin mi?` / `İptal` / `Sil`) rather than a browser alert modal; always visible on touch devices (`@media (hover: none)` and `<= 860px`).

### Interactive Citation Chips
- Rendered as compact pill `<button>` controls below each grounded answer.
- Clicking any chip toggles an inline source detail panel showing full file name, full heading/page path, chunk number, and a one-click `"Yalnızca bu belgede sor"` scope action.

### Progressive Turn Disclosure
- Resting footer shows only quiet response duration (plus warm-ochre `Önbellekten` pill on Redis Semantic Cache HIT) and a subtle `Teknik detaylar` toggle.
- Expanding reveals Cache HIT/MISS, model, token counts, top RRF score, and one-click copyable `TraceId`.

## Do's and Don'ts

### Do:
- **Do** keep the default Reading Room focused on uploading, reading, and citing—place raw RRF/Cosine/FTS scores and system controls inside `Teknik Müfettiş` or `Teknik detaylar`.
- **Do** escape all backend, document, and streamed LLM content before DOM insertion to prevent XSS.
- **Do** use `transform` and `opacity` for transitions and honor `prefers-reduced-motion`.
- **Do** keep keyboard focus visible (`:focus-visible` / `:focus-within`) and synchronize `inert` on background regions when slide-over overlays open.

### Don't:
- **Don't** place kickers or eyebrows above headings.
- **Don't** nest bordered cards inside other bordered panels.
- **Don't** use emojis as UI icons, gradient text, glassmorphism, or decorative `border-left` stripes wider than `1px`.
- **Don't** expose raw vector scores or telemetry badges directly in the primary reading stream when the user hasn't expanded technical details.
