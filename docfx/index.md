---
_layout: landing
_disableBreadcrumb: true
_disableContribution: true
_disableNextArticle: true
title: Jitter Physics 2
description: Jitter2 is a 3D physics engine for .NET written in C#. See how to simulate rigid bodies, joints and cloth in the JitterDemo source code.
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
    <video controls muted playsinline preload="none" width="864" height="640" poster="home/spiral-stack.webp" aria-label="A spiral of blocks collapses, a cloth catches falling shapes, ropes twist together and wooden mannequins tumble down steps.">
      <source src="home/jitter-demo.mp4" type="video/mp4">
      <a href="home/jitter-demo.mp4">Watch JitterDemo</a>
    </video>
    <div class="jp-controls" hidden>
      <button class="jp-toggle" type="button" aria-label="Play JitterDemo"><i class="bi bi-play-fill" aria-hidden="true"></i></button>
      <input type="range" min="0" max="16" step="0.1" value="0" aria-label="Seek in JitterDemo (seconds)">
      <span class="jp-time">0:00 / 0:16</span>
    </div>
    <figcaption aria-live="polite" hidden>
      <span id="stack">Each layer of five loose blocks turns 0.13 radians past a right angle.</span>
      <span id="cloth">Four ball joints pin the corners. Every vertex of the cloth is a rigid body.</span>
      <span id="rope">The motors have a torque limit, so they can stall as the four ropes wind tight.</span>
      <span id="mannequins">A servo in each joint tries to pull the mannequin back into its resting pose.</span>
    </figcaption>
  </figure>
  <section class="jp-scenes" aria-labelledby="jp-scenes-title">
    <div class="jp-columns">
      <h2 class="no-anchor" id="jp-scenes-title">JitterDemo</h2>
      <span>Source on GitHub</span>
    </div>
    <ul>
      <li>
        <button type="button" disabled data-start="0" aria-describedby="stack"><span>0:00</span> Spiral Stack</button>
        <a href="https://github.com/notgiven688/jitterphysics2/blob/main/src/JitterDemo/Demos/SpiralStack.cs">SpiralStack.cs</a>
      </li>
      <li>
        <button type="button" disabled data-start="4.2" aria-describedby="cloth"><span>0:04</span> Cloth</button>
        <a href="https://github.com/notgiven688/jitterphysics2/blob/main/src/JitterDemo/Demos/Demo17.cs">Demo17.cs</a>
      </li>
      <li>
        <button type="button" disabled data-start="7.4" aria-describedby="rope"><span>0:07</span> Rope Twister</button>
        <a href="https://github.com/notgiven688/jitterphysics2/blob/main/src/JitterDemo/Demos/Demo38.cs">Demo38.cs</a>
      </li>
      <li>
        <button type="button" disabled data-start="12" aria-describedby="mannequins"><span>0:12</span> Wooden Mannequins</button>
        <a href="https://github.com/notgiven688/jitterphysics2/blob/main/src/JitterDemo/Demos/Demo37.cs">Demo37.cs</a>
      </li>
    </ul>
  </section>
</div>

<script type="module" src="home/home.js"></script>
