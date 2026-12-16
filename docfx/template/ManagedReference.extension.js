// DocFX supplies the same group anchor on every overload. Emit it once,
// immediately before the first signature, and keep each member's own ID.
exports.postTransform = function (model) {
  const groups = new Set()
  for (const section of model.children || []) {
    for (const member of section.children || []) {
      if (member.overload && !groups.has(member.overload.id)) {
        member.groupAnchor = member.overload
        groups.add(member.overload.id)
      }

      const syntax = member.syntax || {}
      const value = syntax.return || syntax.propertyValue || syntax.fieldValue || syntax.eventType
      member.valueType = value ? value.type.name[0].value : member.type === 'method' ? 'void' : ''
    }
  }
  return model
}
