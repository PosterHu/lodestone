local-secrets/ - local-only build inputs
=========================================

Everything in this folder except this README is git-ignored. Nothing here is
ever committed, and nothing here is needed to build the public variant.

ClientId.vb
-----------

Present  -> personal build: the app id below is compiled into the assembly.
Absent   -> public build: no app id ships, sign-in needs one supplied at runtime.

To make a personal build, create ClientId.vb in this folder:

    Namespace Accounts

        Friend Module LocalClientId

            Friend Const Value As String = "00000000-0000-0000-0000-000000000000"

        End Module

    End Namespace

Replace the zeros with your Azure application (client) id: the "Application
(client) id" shown on the app registration's Overview page.

Then build normally. Lodestone.Core.vbproj notices the file and compiles it
instead of src\Accounts\LocalClientId.Empty.vb. Delete the file to go back to
the public variant; no other change is needed.

Why the name is not in the repository
-------------------------------------

A client id is not a password, but it is *yours*. If it ships, every clone
authenticates as your app registration and shares its rate limits, and you
cannot revoke the leaked copies without breaking every user at once. Keeping
it here means the published tree stays clean and your own build still works.

Checking which variant you built
--------------------------------

    MicrosoftAuth.ClientIdSource

"public" means no app id is compiled in; "local" means ClientId.vb was used;
"env" means an environment variable won.
