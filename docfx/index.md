---
_layout: landing
_disableBreadcrumb: true
_disableContribution: true
_disableNextArticle: true
title: Jitter Physics 2
description: Jitter2 is a 3D physics engine for .NET. Watch rigid bodies, joints and cloth in motion and build your first simulation in C#.
---

<link rel="stylesheet" href="home/home.css">

<div id="jp-landing">
  <section class="jp-hero" aria-labelledby="jp-title">
    <div class="jp-intro">
      <h1 id="jp-title">A little code.<br>A lot of <span>motion.</span></h1>
      <p>Jitter2 is a 3D physics engine for .NET. Simulate rigid bodies, joints and cloth in pure&nbsp;C#.</p>
      <div class="jp-actions">
        <a class="jp-start" href="~/docs/first-simulation.md">Get started <i class="bi bi-arrow-right" aria-hidden="true"></i></a>
        <a href="~/api/Jitter2.yml">API reference</a>
      </div>
      <div class="jp-meta">.NET 8+ <span>·</span> No native dependencies <span>·</span> MIT</div>
    </div>
    <figure class="jp-player" aria-label="Four scenes from JitterDemo">
      <div class="jp-screen">
        <video controls muted playsinline preload="none" width="864" height="640" poster="home/spiral-stack.webp" aria-label="A spiral of blocks collapses, a cloth catches falling shapes, ropes twist together and wooden mannequins tumble down steps.">
          <source src="home/jitter-demo.mp4" type="video/mp4">
          <a href="home/jitter-demo.mp4">Watch JitterDemo</a>
        </video>
        <button class="jp-film" type="button" aria-label="Play JitterDemo" hidden>
          <span class="jp-caption"><span class="jp-scene">Spiral Stack</span><span class="jp-time"><i class="bi bi-film" aria-hidden="true"></i> <span>0:16</span></span></span>
          <span class="jp-progress" aria-hidden="true"></span>
        </button>
      </div>
      <figcaption hidden>
        <button class="jp-toggle" type="button" aria-label="Play JitterDemo"><i class="bi bi-play-fill" aria-hidden="true"></i></button>
        <span class="visually-hidden" aria-live="polite">Spiral Stack</span>
        <div class="jp-scenes" role="group" aria-label="Jump to a scene">
          <button type="button" data-start="0" data-name="Spiral Stack" aria-current="true">Stack</button>
          <button type="button" data-start="4.2" data-name="Cloth">Cloth</button>
          <button type="button" data-start="7.4" data-name="Soft Body Rope Twister">Rope</button>
          <button type="button" data-start="12" data-name="Wooden Mannequins">Mannequins</button>
        </div>
      </figcaption>
    </figure>
  </section>
  <section class="jp-install" aria-labelledby="jp-install-title">
    <div>
      <h2 class="no-anchor" id="jp-install-title">Install Jitter2</h2>
      <p>Run this in your .NET project.</p>
    </div>
    <div class="jp-command">
      <span aria-hidden="true">›_</span>
      <code>dotnet add package Jitter2</code>
      <button type="button" aria-label="Copy installation command" hidden><i class="bi bi-copy" aria-hidden="true"></i></button>
      <span class="visually-hidden" role="status"></span>
    </div>
  </section>
</div>

<script type="module" src="home/home.js"></script>
