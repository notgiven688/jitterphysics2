---
_layout: landing
_disableBreadcrumb: true
_disableContribution: true
_disableNextArticle: true
title: Jitter Physics 2
description: Jitter2 is a 3D physics engine for .NET written in C#. Watch four JitterDemo scenes and build your first simulation.
---

<link rel="stylesheet" href="home/home.css">

<div id="jp-landing">
  <section class="jp-intro" aria-labelledby="jp-title">
    <h1 id="jp-title">Jitter Physics 2</h1>
    <p>Jitter is a 3D physics engine for rigid and soft bodies. It’s written in C# and runs on .NET&nbsp;8 or later without native dependencies.</p>
    <div class="jp-command">
      <code>dotnet add package Jitter2</code>
      <button type="button" aria-label="Copy installation command" hidden><i class="bi bi-copy" aria-hidden="true"></i></button>
      <span class="visually-hidden" role="status"></span>
    </div>
    <p class="jp-precision">For double precision, use <a href="https://www.nuget.org/packages/Jitter2.Double">Jitter2.Double</a>.</p>
    <div class="jp-links">
      <a href="~/docs/first-simulation.md">Your first simulation</a>
      <a href="~/api/Jitter2.yml">API reference</a>
    </div>
  </section>
  <figure class="jp-player" aria-label="Four scenes from JitterDemo">
    <video controls muted playsinline preload="none" width="960" height="720" poster="home/colosseum.webp" aria-label="A sphere crashes through a block Colosseum, a cloth catches falling shapes, four ropes twist together and wooden mannequins tumble onto steps and a bench.">
      <source src="home/jitter-demo.mp4" type="video/mp4">
      <a href="home/jitter-demo.mp4">Watch JitterDemo</a>
    </video>
    <div class="jp-controls" hidden>
      <button class="jp-toggle" type="button" aria-label="Play JitterDemo"><i class="bi bi-play-fill" aria-hidden="true"></i></button>
      <input type="range" min="0" max="18" step="0.1" value="0" aria-label="Seek in JitterDemo (seconds)">
      <span class="jp-time">0:00 / 0:18</span>
    </div>
    <figcaption aria-live="polite" hidden>
      <span id="colosseum">The Colosseum has 8,817 loose blocks. Watch the far wall as the sphere breaks through.</span>
      <span id="cloth">Four joints pin the corners. Each of the cloth’s 1,681 vertices is a rigid body.</span>
      <span id="rope">Two motors spin in opposite directions. The ropes collide as they twist into a braid.</span>
      <span id="mannequins">As the mannequins fall, servos in their joints pull them back toward a resting pose.</span>
    </figcaption>
  </figure>
  <div class="jp-scenes" role="group" aria-label="Play a JitterDemo scene">
    <button type="button" disabled data-start="0" aria-describedby="colosseum">Colosseum</button>
    <button type="button" disabled data-start="5" aria-describedby="cloth">Cloth</button>
    <button type="button" disabled data-start="9" aria-describedby="rope">Rope Twister</button>
    <button type="button" disabled data-start="13.5" aria-describedby="mannequins">Wooden Mannequins</button>
  </div>
</div>

<script type="module" src="home/home.js"></script>
