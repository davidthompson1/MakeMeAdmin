# Make Me Admin
Make Me Admin is a simple application for Windows that allows standard user accounts to be elevated to administrator-level, on a temporary basis.

You can find documentation in the [wiki](https://github.com/pseymour/MakeMeAdmin/wiki).


## Reasoned Access custom edition

This fork adds mandatory service-validated reasons, a service-synchronized tray
countdown and administrator-controlled extensions. See [the build, deployment,
configuration and Windows test guide](docs/REASONED-ACCESS.md). Modified 7 December
2026; upstream attribution and GPL-3.0 licensing are preserved.

The Windows installer workflow creates unsigned x64 test MSI artifacts. No build
or test workflow installs or deploys the application.
