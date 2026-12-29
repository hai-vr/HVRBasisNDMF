# HVR Basis NDMF Hook

Runs NDMF avatar build plugins when Basis builds an avatar.

Part of the Basis Labs preset. Add it to a Basis project with the [Basis Package Manager](https://github.com/BasisVR/BasisPackageManager):

```
basispm add-git BasisVR/HVRBasisNDMF
```

## Modular Avatar

With [Modular Avatar](https://modular-avatar.nadena.dev/) 1.19.0 or a later 1.x version, and HVR Basis Comms 1.0.0 or later, these components work on Basis avatars. They are
converted to Vixxy controls, mesh regions and Basis constraints when the avatar is built, with no animators:

- Object Toggle, Shape Changer, Material Setter, Material Swap, Mesh Cutter, and Blendshape Sync for the shapes that a Shape Changer sets.
- Menu Item: toggles, buttons (as toggles), sub-menus, and radial puppets (as sliders).
- Parameters: names, internal parameters, default values, saved and synced settings of the menu items.
- World Fixed Object. The object still turns off with the objects it was in. As with the constraint that Modular Avatar uses, it grows and shrinks with the avatar.

Not supported: Reactive Move only gets its initial state, and two-axis and four-axis puppets are left out of the menu. The build shows a warning for these.

License: see `LICENSE`. The code in `Scripts/Editor/ModularAvatar/ThirdParty/ModularAvatar` is copied from Modular Avatar, see `LICENSE-ModularAvatar.md` in that folder.
