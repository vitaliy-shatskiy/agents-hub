/** Keys separated by a space ("Ctrl K") each get their own cap. */
export function Kbd({ children }: { children: string }) {
  const caps = children.split(" ").filter(Boolean);
  if (caps.length < 2) return <kbd className="ah-kbd">{children}</kbd>;
  return (
    <span className="ah-keys">
      {caps.map((k, i) => (
        <kbd key={i} className="ah-kbd">
          {k}
        </kbd>
      ))}
    </span>
  );
}
