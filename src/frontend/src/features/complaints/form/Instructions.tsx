/** Renders configured instruction text: lines starting with "- " become a bullet list, other lines paragraphs. */
export function Instructions({ text }: { text: string }) {
  const blocks: (string | string[])[] = [];
  let list: string[] | null = null;
  for (const raw of text.split('\n')) {
    const line = raw.trim();
    if (!line) {
      list = null;
      continue;
    }
    if (line.startsWith('- ')) {
      if (!list) {
        list = [];
        blocks.push(list);
      }
      list.push(line.slice(2));
    } else {
      list = null;
      blocks.push(line);
    }
  }
  return (
    <div className="stack-sm">
      {blocks.map((block, i) =>
        Array.isArray(block) ? (
          <ul key={i} className="stack-sm">
            {block.map((item, j) => <li key={j}>{item}</li>)}
          </ul>
        ) : (
          <p key={i}>{block}</p>
        ),
      )}
    </div>
  );
}
