ED2K bootstrap data
===================

aria2-next has no built-in ED2K server or Kad contacts, so without these files
an ed2k:// download sits at 0 sources forever.

  server.met  eMule server list (max 21 servers at the time of the snapshot)
  nodes.dat   Kad bootstrap contacts

Source: https://upd.emule-security.org/  (downloaded 2026-11-27)

The app copies both files to
%LOCALAPPDATA%\AriaDownloader\engine\ed2k\ on first start and never
overwrites existing files. To use a fresher list, download new files from the
same source and replace them in that directory, or delete them to get the
bundled copies back.

These are network address lists, not program code. They are refreshed only when
a new build ships new copies.
