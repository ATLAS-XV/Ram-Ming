# Security

Please do not write about a security problem in a public issue. Open the [Security tab](https://github.com/ATLAS-XV/Ram-Ming/security) of this project, choose **Report a vulnerability**, and say what goes wrong and how to see it.

Only the newest version gets fixes. This is a hobby project, so there is no promised time for an answer.

Good to know:

- Ram-Ming and its installer run with your ordinary rights, refuse to run as administrator, and make no connection to the internet.
- Both load Windows' own libraries only from the Windows folder. A `.config` file with the name of the program next to it (such as `Ram-Ming-Setup.exe.config`) is read by .NET itself before the program starts. If you find one in your Downloads folder, delete it before you install.
