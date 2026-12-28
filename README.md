# videohub-router-dotnet

A .NET 10 desktop control surface for Blackmagic Design Videohub routers, built with
[CushtyUI](https://github.com/Geevo/CushtyUI). It speaks the Videohub Ethernet Protocol v2.3 over TCP port 9990.

## Run

Run the built-in 16 × 16 simulator:

```sh
dotnet run
```

Connect to a router instead:

```sh
dotnet run -- --host 192.168.1.50
dotnet run -- --host 192.168.1.50 --port 9990
```

Set the simulator size with `--size 8`. Hardware connections retry every five seconds after a failure.

## Use

Input ports appear across the top and output ports down the side. Select a cell to route an input to an output;
updates from a connected router appear in the matrix. Select a port label to rename it. Output lock controls
show the router's lock state and allow locking, unlocking, or force-unlocking an output.

The simulator supports route disconnection; the hardware protocol does not define disconnecting an output.
Port indices are 0-based in protocol commands (index 0 is chassis port 1).
