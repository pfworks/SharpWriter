// Builds #Writer's SRD library (14.3) from the System Reference Document 5.2.1:
//
//   dotnet run --project tools/srd -- <SRD_CC_v5.2.1.pdf>                writes SharpWriter/Assets/srd-5.2.1.json
//   dotnet run --project tools/srd -- <pdf> --dump <from> <to> <out.txt>  the pages' lines, with fonts, to look at
//
// The PDF is Wizards of the Coast's, under CC-BY-4.0; download it from
// https://www.dndbeyond.com/srd. It is not kept in the repository; the JSON
// made from it is, and carries the credit the licence asks for.

if (args.Length >= 5 && args[1] == "--dump")
{
    using var output = new StreamWriter(args[4]);
    srd.Dump.Pages(args[0], int.Parse(args[2]), int.Parse(args[3]), output);
    return 0;
}

if (args.Length < 1 || !File.Exists(args[0]))
{
    Console.WriteLine("Give the path of SRD_CC_v5.2.1.pdf.");
    return 1;
}
return srd.Extract.Run(args[0]);
