# Wargame Tutor

Short interactive lessons that teach the concepts behind Warhammer 40,000, using original units on a virtual
battlefield. It is unofficial and not affiliated with or endorsed by Games Workshop.

The design is in [`docs/specs/2026-12-25-wargame-tutor.md`](../../docs/specs/2026-12-25-wargame-tutor.md).

## Play it

The version on `main` is published to <https://anbora.dk/Yaeger/wargame-tutor/> together with the docs, by
`.github/workflows/docs.yml`. To run your own copy:

```bash
dotnet run --project Apps/WargameTutor/WargameTutor.Web
```

Then open the printed `http://localhost:...` address in a browser.

## Test it in a browser

With the app running and [Playwright](https://playwright.dev) installed for Node:

```bash
node Apps/WargameTutor/e2e/lesson-one.mjs http://localhost:<port>/
```

Add a folder as a second argument to save screenshots there.
