# Offline raster and PDF smoke

From the repository root:

```sh
dotnet run --project scripts/verify-image-processing -c Release
```

This calls the production image services with synthetic PNG, JPEG, WebP and
two-page PDF fixtures. It checks pixel dimensions and rotation direction,
PNG crop transparency and RGB in JPEG previews, first-page PDF rendering at
200 DPI, and the banner eyelet overlay and cache. It does not start the API or contact the database or
external services. After NuGet packages are restored, add `--no-restore` for a
fully offline run.
