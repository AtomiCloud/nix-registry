using App;

await UseAccessors.Run();
UseOverridden.Run();
UseNamed.Run();
UseDelegates.Run();
UseGiven.Run();
UseRefs.Run();
UseConstructors.Run();
UsePartial.Run();
UseIncluded.Run();
UseTuples.Run();
Lib.SignaturesCases.Signatures.Run(args.Length == 0);
#if NET10_0_OR_GREATER
UseField.Run();
UsePartialMembers.Run();
#endif
