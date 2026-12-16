---
_disableToc: true
_disableBreadcrumb: true
_disableNextArticle: true
_disableContribution: true
description: Explore how Jitter2 detects collisions and measures penetration depth with interactive examples.
---

# Articles

Explore Jitter2’s collision algorithms with interactive examples.

<ul class="article-list">
  <li>
    <h2 class="no-anchor"><a href="iterative-speculative-contact-discovery.md">Iterative Speculative Contact Discovery</a></h2>
    <p>A sphere hits a panel and sets it spinning toward a second sphere. How can the solver catch both contacts in a single time step?</p>
    <a class="example-link" href="iterative-speculative-contact-discovery.md#demo"><i class="bi bi-play-circle" aria-hidden="true"></i> Compare contact methods</a>
    <svg viewBox="0 0 180 120" aria-hidden="true" fill="none" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round">
      <path d="M37 33H91m-8-7 8 7-8 7" stroke="#ffab5d"/>
      <g fill="#274b78" stroke="#9fcaff">
        <circle cx="26" cy="33" r="13"/>
        <circle cx="74" cy="90" r="13"/>
      </g>
      <rect x="107" y="12" width="10" height="96" rx="2" fill="#65758d" stroke="#c7d2e3"/>
      <rect x="107" y="12" width="10" height="96" rx="2" transform="rotate(26 112 60)" stroke="#ffab5d" stroke-dasharray="4 5"/>
      <circle cx="112" cy="60" r="4" fill="white"/>
    </svg>
  </li>
  <li>
    <h2 class="no-anchor"><a href="mpr-and-epa.md">MPR and EPA for Penetration Depth</a></h2>
    <p>When two shapes overlap deeply, MPR can miss the shortest way to separate them. See how EPA finds a closer boundary.</p>
    <a class="example-link" href="mpr-and-epa.md#demo"><i class="bi bi-play-circle" aria-hidden="true"></i> Compare penetration depths</a>
    <svg viewBox="0 0 180 120" aria-hidden="true" fill="none" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round">
      <rect x="17" y="56" width="101" height="32" rx="2" fill="#65758d" stroke="#c7d2e3"/>
      <circle cx="99" cy="63" r="22" fill="#274b78" fill-opacity=".85" stroke="#9fcaff"/>
      <path d="M99 63h59" stroke="#ffab5d" stroke-dasharray="5 5"/>
      <path d="m151 56 7 7-7 7" stroke="#ffab5d"/>
      <path d="M99 63V18m-7 7 7-7 7 7" stroke="#74dbb0"/>
      <circle cx="99" cy="63" r="3" fill="white"/>
    </svg>
  </li>
</ul>
